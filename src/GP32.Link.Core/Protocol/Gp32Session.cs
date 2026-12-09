using System.Diagnostics;
using GP32.Link.Core.Logging;

namespace GP32.Link.Core.Protocol;

public sealed record UsbCommandRecord(
    LogCommand Command,
    string Path,
    long Bytes,
    LogOutcome Outcome,
    TimeSpan Duration,
    IReadOnlyList<string>? Diagnostics);

public enum SessionFailure
{
    NotConnected,
    LinkLost,
    Superseded,
}

/// <summary>A session failure associated with the generation observed when it occurred.</summary>
public sealed class Gp32SessionException : Exception
{
    public Gp32SessionException(SessionFailure failure, string message, Exception? inner = null, long generation = 0)
        : base(message, inner)
    {
        Failure = failure;
        Generation = generation;
    }

    public SessionFailure Failure { get; }
    /// <summary>The lost generation for LinkLost, or the current generation for NotConnected and Superseded.</summary>
    public long Generation { get; }
}

/// <summary>Reports whether a link was disconnected and any errors during shutdown.</summary>
public sealed record DisconnectResult(bool WasConnected, Exception? EndLinkError, Exception? CloseError = null);

/// <summary>
/// Serializes GP32 link operations. The factory must return a fresh link on every call. Callbacks run
/// on the caller's context, must not call this session, and must not retain the protocol beyond their operation.
/// </summary>
public sealed class Gp32Session
{
    private readonly Func<IUsbLink> _factory;
    private readonly Func<UsbCommandRecord, Task>? _onCommand;
    private readonly Action<Exception>? _onLogError;
    private readonly SemaphoreSlim _queue = new(1, 1);
    private readonly object _stateGate = new();
    private IUsbLink? _link;
    private Gp32Protocol? _protocol;
    private long _generation;
    private bool _verboseHexDump;

    public Gp32Session(
        Func<IUsbLink> factory,
        Func<UsbCommandRecord, Task>? onCommand = null,
        Action<Exception>? onLogError = null)
    {
        _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        _onCommand = onCommand;
        _onLogError = onLogError;
    }

    /// <summary>A UI hint reflecting the published link/protocol pair; safety decisions should use a pinned generation.</summary>
    public bool IsConnected
    {
        get
        {
            lock (_stateGate)
                return _link is not null && _protocol is not null;
        }
    }

    /// <summary>The monotonic session generation, incremented when a link is published or detached.</summary>
    public long Generation
    {
        get
        {
            lock (_stateGate)
                return _generation;
        }
    }

    /// <summary>The connected generation, read atomically with the published link/protocol pair; null when disconnected.</summary>
    public long? ConnectedGeneration
    {
        get
        {
            lock (_stateGate)
                return _link is not null && _protocol is not null ? _generation : null;
        }
    }

    public bool VerboseHexDump
    {
        get
        {
            lock (_stateGate)
                return _verboseHexDump;
        }
        set
        {
            lock (_stateGate)
            {
                _verboseHexDump = value;
                if (_link is not null)
                    _link.VerboseHexDump = value;
            }
        }
    }

    /// <summary>
    /// Connects and initializes a fresh link. The cancellation token only guards waiting for the session queue;
    /// initialize runs on the caller's context and receives no cancellation token. Callbacks must not call this session.
    /// </summary>
    public async Task<T> ConnectAsync<T>(Func<Gp32Protocol, Task<T>> initialize, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(initialize);
        await _queue.WaitAsync(ct);
        IUsbLink? link = null;
        Gp32Protocol? protocol = null;
        try
        {
            lock (_stateGate)
            {
                if (_link is not null)
                    throw new InvalidOperationException("The GP32 session is already connected.");
            }

            link = _factory() ?? throw new InvalidOperationException("The USB link factory returned null.");
            lock (_stateGate)
                link.VerboseHexDump = _verboseHexDump;

            await Task.Run(link.Connect);
            protocol = new Gp32Protocol(link);
            var value = await initialize(protocol);
            if (protocol.IsFaulted)
                throw new Gp32LinkFaultedException(protocol.FaultReason ?? "Il protocollo GP32 è fuori sincronia.");

            lock (_stateGate)
            {
                link.VerboseHexDump = _verboseHexDump;
                _link = link;
                _protocol = protocol;
                _generation++;
            }

            return value;
        }
        catch
        {
            if (link is not null)
            {
                if (protocol is not null && !protocol.IsFaulted)
                {
                    try
                    {
                        await Task.Run(protocol.EndLinkMode);
                    }
                    catch
                    {
                        // Preserve the initialization failure while still disposing this link.
                    }
                }

                try
                {
                    await Task.Run(link.Dispose);
                }
                catch
                {
                    // Preserve the connection failure.
                }
            }

            throw;
        }
        finally
        {
            _queue.Release();
        }
    }

    /// <summary>
    /// Runs one command against the current link, optionally requiring a pinned generation. onStarted and work run
    /// on the caller's context and must not call this session; work must not await UI. onCommand is awaited under the
    /// queue and must not await dialogs. The caller must not retain the protocol beyond the operation.
    /// </summary>
    public async Task<T> RunAsync<T>(
        LogCommand command,
        string path,
        Func<Gp32Protocol, Task<(T Value, long Bytes)>> work,
        bool log = true,
        long? expectedGeneration = null,
        Action? onStarted = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(work);
        await _queue.WaitAsync(ct);
        try
        {
            ct.ThrowIfCancellationRequested();

            IUsbLink? link;
            Gp32Protocol? protocol;
            long generation;
            lock (_stateGate)
            {
                link = _link;
                protocol = _protocol;
                generation = _generation;
            }

            if (link is null || protocol is null)
                throw new Gp32SessionException(SessionFailure.NotConnected, "The GP32 is not connected.", generation: generation);
            if (expectedGeneration is not null && expectedGeneration.Value != generation)
                throw new Gp32SessionException(SessionFailure.Superseded, "The GP32 session has been replaced.", generation: generation);

            return await RunCommandAsync(command, path, work, log, link, protocol, generation, onStarted);
        }
        finally
        {
            _queue.Release();
        }
    }

    private async Task<T> RunCommandAsync<T>(
        LogCommand command,
        string path,
        Func<Gp32Protocol, Task<(T Value, long Bytes)>> work,
        bool log,
        IUsbLink link,
        Gp32Protocol protocol,
        long generation,
        Action? onStarted)
    {
        var stopwatch = Stopwatch.StartNew();
        long diagStart = 0;
        long bytes = 0;
        var captureDiagnostics = link.VerboseHexDump;
        var outcome = LogOutcome.Ok();
        try
        {
            try
            {
                if (captureDiagnostics)
                    diagStart = link.DiagCount;
                onStarted?.Invoke();

                var result = await work(protocol);
                bytes = result.Bytes;
                return result.Value;
            }
            catch (Exception exception)
            {
                outcome = LogOutcome.Error(exception.Message);
                if (protocol.RequiresReconnect(exception))
                {
                    var detail = exception is OperationCanceledException && protocol.IsFaulted
                        ? protocol.FaultReason ?? exception.Message
                        : exception.Message;
                    await CloseLostSession(link);
                    throw new Gp32SessionException(SessionFailure.LinkLost, detail, exception, generation);
                }

                throw;
            }
        }
        finally
        {
            stopwatch.Stop();
            if (log)
                await ReportCommandAsync(command, path, bytes, outcome, stopwatch.Elapsed, link, diagStart, captureDiagnostics);
        }
    }

    public async Task<DisconnectResult> DisconnectAsync()
    {
        await _queue.WaitAsync();
        try
        {
            IUsbLink? link;
            Gp32Protocol? protocol;
            lock (_stateGate)
            {
                link = _link;
                protocol = _protocol;
            }

            if (link is null || protocol is null)
                return new DisconnectResult(false, null);

            Exception? endLinkError = null;
            if (!protocol.IsFaulted)
            {
                try
                {
                    await Task.Run(protocol.EndLinkMode);
                }
                catch (Exception exception)
                {
                    endLinkError = exception;
                }
            }

            Detach(link);
            Exception? closeError = null;
            try
            {
                await Task.Run(link.Dispose);
            }
            catch (Exception exception)
            {
                closeError = exception;
            }
            return new DisconnectResult(true, endLinkError, closeError);
        }
        finally
        {
            _queue.Release();
        }
    }

    private async Task CloseLostSession(IUsbLink link)
    {
        lock (_stateGate)
        {
            if (!ReferenceEquals(_link, link))
                return;
            _link = null;
            _protocol = null;
            _generation++;
        }

        try
        {
            await Task.Run(link.Dispose);
        }
        catch
        {
            // A lost-link exception remains the command's observable failure.
        }
    }

    private void Detach(IUsbLink link)
    {
        lock (_stateGate)
        {
            if (!ReferenceEquals(_link, link))
                return;
            _link = null;
            _protocol = null;
            _generation++;
        }
    }

    private async Task ReportCommandAsync(
        LogCommand command,
        string path,
        long bytes,
        LogOutcome outcome,
        TimeSpan duration,
        IUsbLink? link,
        long diagStart,
        bool captureDiagnostics)
    {
        if (_onCommand is null)
            return;

        try
        {
            var diagnostics = captureDiagnostics && link is not null ? link.DiagSince(diagStart) : null;
            await _onCommand(new UsbCommandRecord(command, path, bytes, outcome, duration, diagnostics));
        }
        catch (Exception exception)
        {
            try
            {
                _onLogError?.Invoke(exception);
            }
            catch
            {
                // Logging failures must not change the command result.
            }
        }
    }
}
