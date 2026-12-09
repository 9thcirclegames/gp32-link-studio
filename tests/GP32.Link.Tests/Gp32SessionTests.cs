using GP32.Link.Core.Logging;
using GP32.Link.Core.Protocol;
using Xunit;

namespace GP32.Link.Tests;

public sealed class Gp32SessionTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task ConnectPublishesInitializedProtocolAndAppliesVerboseSetting()
    {
        var link = new FakeLink();
        var nextLink = new FakeLink();
        var links = new Queue<FakeLink>([link, nextLink]);
        var session = new Gp32Session(() => links.Dequeue()) { VerboseHexDump = true };
        var initializeCalls = 0;

        var value = await session.ConnectAsync(_ =>
        {
            initializeCalls++;
            return Task.FromResult(42);
        }).WaitAsync(Timeout);

        Assert.Equal(42, value);
        Assert.Equal(1, initializeCalls);
        Assert.True(session.IsConnected);
        Assert.Equal(1, session.Generation);
        Assert.Equal(1, session.ConnectedGeneration);
        Assert.True(link.VerboseHexDump);

        session.VerboseHexDump = false;
        Assert.False(link.VerboseHexDump);
        session.VerboseHexDump = true;
        await session.DisconnectAsync().WaitAsync(Timeout);
        Assert.Null(session.ConnectedGeneration);
        await session.ConnectAsync(_ => Task.FromResult(0)).WaitAsync(Timeout);
        Assert.True(nextLink.VerboseHexDump);
        Assert.Equal(3, session.ConnectedGeneration);
    }

    [Fact]
    public async Task ConnectFailureDisposesLinkAndReleasesQueueForRetry()
    {
        var failed = new FakeLink { ConnectFailure = new InvalidOperationException("connect failed") };
        failed.DisposeFailure = new IOException("dispose failed");
        var recovered = new FakeLink();
        var links = new Queue<FakeLink>([failed, recovered]);
        var session = new Gp32Session(() => links.Dequeue());

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            session.ConnectAsync(_ => Task.FromResult(0)).WaitAsync(Timeout));

        Assert.Equal("connect failed", exception.Message);
        Assert.Equal(1, failed.DisposeCount);
        Assert.False(session.IsConnected);
        Assert.Equal(0, session.Generation);

        await session.ConnectAsync(_ => Task.FromResult(1)).WaitAsync(Timeout);
        Assert.True(session.IsConnected);
        Assert.Equal(1, session.Generation);
    }

    [Fact]
    public async Task FaultedInitializationDisposesWithoutSendingEndLinkMode()
    {
        var link = new FakeLink();
        link.Transport.Reply((byte)Gp32Command.Refused);
        var session = new Gp32Session(() => link);

        await Assert.ThrowsAsync<Gp32ProtocolException>(() =>
            session.ConnectAsync(protocol => Task.Run(() => protocol.GetInfo())).WaitAsync(Timeout));

        Assert.False(session.IsConnected);
        Assert.Equal(1, link.DisposeCount);
        Assert.Single(link.Transport.Writes);
        Assert.Equal((byte)Gp32Command.GetSmcInfo, link.Transport.Writes[0][0]);
    }

    [Fact]
    public async Task InitializationThatSwallowsProtocolFaultStillFailsAndSkipsEndLink()
    {
        var link = new FakeLink();
        link.Transport.Reply((byte)Gp32Command.Refused);
        var session = new Gp32Session(() => link);

        await Assert.ThrowsAsync<Gp32LinkFaultedException>(() => session.ConnectAsync(protocol =>
        {
            try
            {
                protocol.GetInfo();
            }
            catch (Gp32ProtocolException)
            {
                // Initialization deliberately swallowed the protocol error.
            }
            return Task.FromResult(0);
        }).WaitAsync(Timeout));

        Assert.False(session.IsConnected);
        Assert.Equal(1, link.DisposeCount);
        Assert.Equal(0, link.EndLinkModeSequence);
        Assert.Single(link.Transport.Writes);
    }

    [Fact]
    public async Task HealthyInitializationFailureAttemptsEndLinkBeforeDisposing()
    {
        var link = new FakeLink();
        var session = new Gp32Session(() => link);
        var expected = new InvalidOperationException("initialization failed");

        var actual = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            session.ConnectAsync<int>(_ => Task.FromException<int>(expected)).WaitAsync(Timeout));

        Assert.Same(expected, actual);
        Assert.False(session.IsConnected);
        Assert.Equal(1, link.DisposeCount);
        Assert.True(link.EndLinkModeSequence > 0);
        Assert.True(link.EndLinkModeSequence < link.DisposeSequence);
        Assert.Equal((byte)Gp32Command.EndLinkMode, Assert.Single(link.Transport.Writes)[0]);
    }

    [Fact]
    public async Task InitializationFailureSurvivesEndLinkAndDisposeFailures()
    {
        var link = new FakeLink
        {
            WriteFailure = new IOException("end failed"),
            DisposeFailure = new IOException("dispose failed"),
        };
        var session = new Gp32Session(() => link);
        var expected = new InvalidOperationException("initialization failed");

        var actual = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            session.ConnectAsync<int>(_ => Task.FromException<int>(expected)).WaitAsync(Timeout));

        Assert.Same(expected, actual);
        Assert.True(link.EndLinkModeSequence > 0);
        Assert.True(link.EndLinkModeSequence < link.DisposeSequence);
        Assert.Equal(1, link.DisposeCount);
        Assert.False(session.IsConnected);
    }

    [Fact]
    public async Task RunReturnsValueAndReportsCommandRecord()
    {
        var link = new FakeLink();
        var records = new List<UsbCommandRecord>();
        var session = new Gp32Session(() => link, record =>
        {
            records.Add(record);
            return Task.CompletedTask;
        }) { VerboseHexDump = true };
        await session.ConnectAsync(_ => Task.FromResult(0)).WaitAsync(Timeout);

        var value = await session.RunAsync(
            LogCommand.Get,
            @"gp:\GAME\A.BIN",
            _ =>
            {
                link.AddDiagnostic("packet sent");
                return Task.FromResult(("done", 12L));
            }).WaitAsync(Timeout);

        Assert.Equal("done", value);
        var record = Assert.Single(records);
        Assert.Equal(LogCommand.Get, record.Command);
        Assert.Equal(@"gp:\GAME\A.BIN", record.Path);
        Assert.Equal(12, record.Bytes);
        Assert.Equal("ok", record.Outcome.WireText);
        Assert.InRange(record.Duration, TimeSpan.Zero, Timeout);
        Assert.Equal(new[] { "packet sent" }, record.Diagnostics);
        Assert.True(session.IsConnected);

        await session.RunAsync(LogCommand.Ls, "", _ => Task.FromResult((0, 0L))).WaitAsync(Timeout);
    }

    [Fact]
    public async Task DiagnosticsAreNullWhenVerboseHexDumpIsOff()
    {
        var records = new List<UsbCommandRecord>();
        var session = new Gp32Session(() => new FakeLink(), record =>
        {
            records.Add(record);
            return Task.CompletedTask;
        });
        await session.ConnectAsync(_ => Task.FromResult(0)).WaitAsync(Timeout);

        await session.RunAsync(LogCommand.Info, "", _ => Task.FromResult((0, 0L))).WaitAsync(Timeout);

        Assert.Null(Assert.Single(records).Diagnostics);
    }

    [Fact]
    public async Task NonReconnectFailureIsRecordedAndLeavesSessionConnected()
    {
        var link = new FakeLink();
        var records = new List<UsbCommandRecord>();
        var session = new Gp32Session(() => link, record =>
        {
            records.Add(record);
            return Task.CompletedTask;
        });
        await session.ConnectAsync(_ => Task.FromResult(0)).WaitAsync(Timeout);
        var expected = new IOException("ordinary failure");

        var actual = await Assert.ThrowsAsync<IOException>(() => session.RunAsync(
            LogCommand.Put,
            "A.BIN",
            _ => Task.FromException<(int, long)>(expected)).WaitAsync(Timeout));

        Assert.Same(expected, actual);
        Assert.True(session.IsConnected);
        Assert.Equal("error: ordinary failure", Assert.Single(records).Outcome.WireText);
        await session.RunAsync(LogCommand.Ls, "", _ => Task.FromResult((0, 0L))).WaitAsync(Timeout);
    }

    [Fact]
    public async Task UsbLinkFailureClosesWithoutEndLinkModeAndRejectsNextCommand()
    {
        var link = new FakeLink();
        var records = new List<UsbCommandRecord>();
        var session = new Gp32Session(() => link, record =>
        {
            records.Add(record);
            return Task.CompletedTask;
        });
        await session.ConnectAsync(_ => Task.FromResult(0)).WaitAsync(Timeout);
        var priorGeneration = session.Generation;
        link.DisposeFailure = new IOException("dispose failed after link loss");

        var exception = await Assert.ThrowsAsync<Gp32SessionException>(() => session.RunAsync(
            LogCommand.Info,
            "",
            protocol => Task.Run(() =>
            {
                link.Transport.ThrowOnRead(UsbLinkException.FromWin32("read", 1167));
                protocol.GetInfo();
                return (0, 0L);
            })).WaitAsync(Timeout));

        Assert.Equal(SessionFailure.LinkLost, exception.Failure);
        Assert.Equal(priorGeneration, exception.Generation);
        Assert.IsType<UsbLinkException>(exception.InnerException);
        Assert.False(session.IsConnected);
        Assert.Null(session.ConnectedGeneration);
        Assert.Equal(priorGeneration + 1, session.Generation);
        Assert.Equal(1, link.DisposeCount);
        Assert.Single(link.Transport.Writes);
        Assert.Equal("error: " + exception.Message, Assert.Single(records).Outcome.WireText);

        var workInvoked = false;
        var notConnected = await Assert.ThrowsAsync<Gp32SessionException>(() => session.RunAsync(
            LogCommand.Info,
            "",
            _ =>
            {
                workInvoked = true;
                return Task.FromResult((0, 0L));
            }).WaitAsync(Timeout));
        Assert.Equal(SessionFailure.NotConnected, notConnected.Failure);
        Assert.Equal(priorGeneration + 1, notConnected.Generation);
        Assert.False(workInvoked);
        Assert.Single(records);
        Assert.False((await session.DisconnectAsync().WaitAsync(Timeout)).WasConnected);
    }

    [Fact]
    public async Task MidTransferCancellationThatFaultsProtocolBecomesLinkLostWithFaultReason()
    {
        var link = new FakeLink();
        var session = new Gp32Session(() => link);
        Gp32Protocol? protocol = null;
        await session.ConnectAsync(current =>
        {
            protocol = current;
            return Task.FromResult(0);
        }).WaitAsync(Timeout);
        var cancellation = new OperationCanceledException("transfer cancelled");
        link.Transport.Reply(FakeTransport.UInt32(1));
        link.Transport.Reply(FakeTransport.UInt32(1));
        link.Transport.ThrowOnRead(cancellation);

        var exception = await Assert.ThrowsAsync<Gp32SessionException>(() => session.RunAsync(
            LogCommand.Get,
            "",
            current => Task.Run(async () =>
            {
                await current.GetFileAsync(@"gp:\GAME\A.BIN", Stream.Null);
                return (0, 0L);
            })).WaitAsync(Timeout));

        Assert.Equal(SessionFailure.LinkLost, exception.Failure);
        Assert.Same(cancellation, exception.InnerException);
        Assert.NotNull(protocol?.FaultReason);
        Assert.Equal(protocol!.FaultReason, exception.Message);
        Assert.False(session.IsConnected);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LoggingCallbackFailureIsSwallowedAndQueueRemainsUsable(bool asynchronous)
    {
        var link = new FakeLink();
        var loggedErrors = new List<Exception>();
        Func<UsbCommandRecord, Task> onCommand = asynchronous
            ? async _ =>
            {
                await Task.Yield();
                throw new InvalidOperationException("callback failed");
            }
            : _ => throw new InvalidOperationException("callback failed");
        var session = new Gp32Session(() => link, onCommand, loggedErrors.Add);
        await session.ConnectAsync(_ => Task.FromResult(0)).WaitAsync(Timeout);

        Assert.Equal(9, await session.RunAsync(LogCommand.Info, "", _ => Task.FromResult((9, 0L)))
            .WaitAsync(Timeout));
        Assert.Equal("callback failed", Assert.Single(loggedErrors).Message);

        var expected = new IOException("work failed");
        var actual = await Assert.ThrowsAsync<IOException>(() => session.RunAsync(
            LogCommand.Info,
            "",
            _ => Task.FromException<(int, long)>(expected)).WaitAsync(Timeout));
        Assert.Same(expected, actual);
        Assert.Equal(2, loggedErrors.Count);

        Assert.Equal(10, await session.RunAsync(LogCommand.Info, "", _ => Task.FromResult((10, 0L)))
            .WaitAsync(Timeout));
    }

    [Fact]
    public async Task LoggingFailureDoesNotReplaceWorkExceptionAndLogErrorFailureIsSwallowed()
    {
        var link = new FakeLink();
        var expected = new IOException("work failed");
        var session = new Gp32Session(
            () => link,
            _ => throw new InvalidOperationException("callback failed"),
            _ => throw new InvalidOperationException("log error failed"));
        await session.ConnectAsync(_ => Task.FromResult(0)).WaitAsync(Timeout);

        var actual = await Assert.ThrowsAsync<IOException>(() => session.RunAsync(
            LogCommand.Info,
            "",
            _ => Task.FromException<(int, long)>(expected)).WaitAsync(Timeout));

        Assert.Same(expected, actual);
        Assert.Equal(11, await session.RunAsync(LogCommand.Info, "", _ => Task.FromResult((11, 0L)))
            .WaitAsync(Timeout));
    }

    [Fact]
    public async Task DisconnectWaitsForRunningCommandThenEndsLinkAndDisposesOnce()
    {
        var link = new FakeLink();
        var session = new Gp32Session(() => link);
        await session.ConnectAsync(_ => Task.FromResult(0)).WaitAsync(Timeout);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var command = session.RunAsync(LogCommand.Get, "", async _ =>
        {
            started.SetResult();
            await release.Task;
            return (1, 1L);
        });
        await started.Task.WaitAsync(Timeout);

        var disconnect = session.DisconnectAsync();
        Assert.False(disconnect.IsCompleted);
        release.SetResult();
        await command.WaitAsync(Timeout);
        var result = await disconnect.WaitAsync(Timeout);

        Assert.True(result.WasConnected);
        Assert.Null(result.EndLinkError);
        Assert.Null(result.CloseError);
        Assert.False(session.IsConnected);
        Assert.Equal(1, link.DisposeCount);
        Assert.Equal((byte)Gp32Command.EndLinkMode, link.Transport.Writes[^1][0]);
        Assert.Equal(2, session.Generation);

        var repeated = await session.DisconnectAsync().WaitAsync(Timeout);
        Assert.False(repeated.WasConnected);
        Assert.Equal(2, session.Generation);
        Assert.Equal(1, link.DisposeCount);
    }

    [Fact]
    public async Task DisconnectCapturesEndLinkFailureAndStillClosesSession()
    {
        var link = new FakeLink();
        var session = new Gp32Session(() => link);
        await session.ConnectAsync(_ => Task.FromResult(0)).WaitAsync(Timeout);
        var expected = new IOException("end failed");
        link.WriteFailure = expected;

        var result = await session.DisconnectAsync().WaitAsync(Timeout);

        Assert.True(result.WasConnected);
        Assert.Same(expected, result.EndLinkError);
        Assert.Null(result.CloseError);
        Assert.False(session.IsConnected);
        Assert.Equal(2, session.Generation);
        Assert.Equal(1, link.DisposeCount);
    }

    [Fact]
    public async Task RunWhileDisconnectedDoesNotInvokeWork()
    {
        var link = new FakeLink();
        var records = new List<UsbCommandRecord>();
        var session = new Gp32Session(() => link, record =>
        {
            records.Add(record);
            return Task.CompletedTask;
        });
        await session.ConnectAsync(_ => Task.FromResult(0)).WaitAsync(Timeout);
        await session.DisconnectAsync().WaitAsync(Timeout);
        var workInvoked = false;
        var started = false;

        var exception = await Assert.ThrowsAsync<Gp32SessionException>(() => session.RunAsync(
            LogCommand.Get,
            "",
            _ =>
            {
                workInvoked = true;
                return Task.FromResult((0, 0L));
            },
            onStarted: () => started = true).WaitAsync(Timeout));

        Assert.Equal(SessionFailure.NotConnected, exception.Failure);
        Assert.False(workInvoked);
        Assert.False(started);
        Assert.Empty(records);
    }

    [Fact]
    public async Task OnStartedFailureReleasesQueueWithoutCallingWork()
    {
        var session = new Gp32Session(() => new FakeLink());
        await session.ConnectAsync(_ => Task.FromResult(0)).WaitAsync(Timeout);
        var expected = new InvalidOperationException("onStarted failed");
        var workRan = false;

        var actual = await Assert.ThrowsAsync<InvalidOperationException>(() => session.RunAsync(
            LogCommand.Info,
            "",
            _ =>
            {
                workRan = true;
                return Task.FromResult((0, 0L));
            },
            onStarted: () => throw expected).WaitAsync(Timeout));

        Assert.Same(expected, actual);
        Assert.False(workRan);
        Assert.Equal(1, await session.RunAsync(LogCommand.Info, "", _ => Task.FromResult((1, 0L)))
            .WaitAsync(Timeout));
    }

    [Fact]
    public async Task CommandCallbackCompletesUnderQueueAndPreservesCommandOrder()
    {
        var records = new List<UsbCommandRecord>();
        var callbackStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseCallback = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var session = new Gp32Session(() => new FakeLink(), record =>
        {
            records.Add(record);
            if (record.Command == LogCommand.Info)
            {
                callbackStarted.SetResult();
                return releaseCallback.Task;
            }
            return Task.CompletedTask;
        });
        await session.ConnectAsync(_ => Task.FromResult(0)).WaitAsync(Timeout);

        var first = session.RunAsync(LogCommand.Info, "", _ => Task.FromResult((1, 1L)));
        await callbackStarted.Task.WaitAsync(Timeout);
        var secondWorkStarted = false;
        var second = session.RunAsync(LogCommand.Ls, "", _ =>
        {
            secondWorkStarted = true;
            return Task.FromResult((2, 2L));
        });

        Assert.False(second.IsCompleted);
        Assert.False(secondWorkStarted);
        releaseCallback.SetResult();
        await Task.WhenAll(first, second).WaitAsync(Timeout);

        Assert.Equal(new[] { LogCommand.Info, LogCommand.Ls }, records.Select(record => record.Command));
        Assert.True(secondWorkStarted);
    }

    [Fact]
    public async Task ConcurrentConnectUsesFactoryOnceAndRejectsSecondConnectInEnglish()
    {
        var link = new FakeLink();
        var factoryCalls = 0;
        var initializeStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseInitialize = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var session = new Gp32Session(() =>
        {
            Interlocked.Increment(ref factoryCalls);
            return link;
        });

        var first = session.ConnectAsync(async _ =>
        {
            initializeStarted.SetResult();
            await releaseInitialize.Task;
            return 1;
        });
        await initializeStarted.Task.WaitAsync(Timeout);
        var second = session.ConnectAsync(_ => Task.FromResult(2));
        releaseInitialize.SetResult();

        Assert.Equal(1, await first.WaitAsync(Timeout));
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => second.WaitAsync(Timeout));

        Assert.Contains("already connected", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("è", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, factoryCalls);
        Assert.Equal(1, link.ConnectCount);
    }

    [Fact]
    public async Task ConcurrentDisconnectClosesOnlyOnce()
    {
        var link = new FakeLink();
        var session = new Gp32Session(() => link);
        await session.ConnectAsync(_ => Task.FromResult(0)).WaitAsync(Timeout);

        var results = await Task.WhenAll(session.DisconnectAsync(), session.DisconnectAsync()).WaitAsync(Timeout);

        Assert.Single(results, result => result.WasConnected);
        Assert.Single(results, result => !result.WasConnected);
        Assert.Equal(1, link.EndLinkModeSequence > 0 ? 1 : 0);
        Assert.Equal(1, link.DisposeCount);
        Assert.Single(link.Transport.Writes);
    }

    [Fact]
    public async Task ConnectQueuedBehindRunSupersedesPinnedRunAndUsesNewLinkForUnpinnedRun()
    {
        var oldLink = new FakeLink();
        var newLink = new FakeLink();
        var links = new Queue<FakeLink>([oldLink, newLink]);
        var records = new List<UsbCommandRecord>();
        var session = new Gp32Session(() => links.Dequeue(), record =>
        {
            records.Add(record);
            return Task.CompletedTask;
        });
        Gp32Protocol? newProtocol = null;
        await session.ConnectAsync(_ => Task.FromResult(0)).WaitAsync(Timeout);
        var oldGeneration = session.Generation;
        var blockerStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseBlocker = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blocker = session.RunAsync(LogCommand.Info, "", async _ =>
        {
            blockerStarted.SetResult();
            await releaseBlocker.Task;
            return (0, 0L);
        });
        await blockerStarted.Task.WaitAsync(Timeout);

        var disconnect = session.DisconnectAsync();
        var connect = session.ConnectAsync(protocol =>
        {
            newProtocol = protocol;
            return Task.FromResult(0);
        });
        var pinnedWorkRan = false;
        var pinned = session.RunAsync(LogCommand.Get, "", _ =>
        {
            pinnedWorkRan = true;
            return Task.FromResult((0, 0L));
        }, expectedGeneration: oldGeneration);
        var unpinnedUsedNewProtocol = false;
        var unpinned = session.RunAsync(LogCommand.Ls, "", protocol =>
        {
            unpinnedUsedNewProtocol = ReferenceEquals(protocol, newProtocol);
            return Task.FromResult((1, 1L));
        });

        releaseBlocker.SetResult();
        await blocker.WaitAsync(Timeout);
        Assert.True((await disconnect.WaitAsync(Timeout)).WasConnected);
        await connect.WaitAsync(Timeout);
        var superseded = await Assert.ThrowsAsync<Gp32SessionException>(() => pinned.WaitAsync(Timeout));
        Assert.Equal(SessionFailure.Superseded, superseded.Failure);
        Assert.Equal(session.Generation, superseded.Generation);
        Assert.False(pinnedWorkRan);
        Assert.Equal(1, await unpinned.WaitAsync(Timeout));
        Assert.True(unpinnedUsedNewProtocol);
        Assert.Equal(new[] { LogCommand.Info, LogCommand.Ls }, records.Select(record => record.Command));
    }

    [Fact]
    public async Task FactoryFailureAndNullResultPropagateAndReleaseQueue()
    {
        var expected = new InvalidOperationException("factory failed");
        var throwing = new Gp32Session(() => throw expected);
        var actual = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            throwing.ConnectAsync(_ => Task.FromResult(0)).WaitAsync(Timeout));
        Assert.Same(expected, actual);

        var nullFactory = new Gp32Session(() => null!);
        var nullException = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            nullFactory.ConnectAsync(_ => Task.FromResult(0)).WaitAsync(Timeout));
        Assert.Contains("returned null", nullException.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ConnectCancellationWhileWaitingDoesNotInvokeFactoryOrInitialize()
    {
        var link = new FakeLink();
        var factoryCalls = 0;
        var session = new Gp32Session(() =>
        {
            Interlocked.Increment(ref factoryCalls);
            return link;
        });
        await session.ConnectAsync(_ => Task.FromResult(0)).WaitAsync(Timeout);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var command = session.RunAsync(LogCommand.Info, "", async _ =>
        {
            started.SetResult();
            await release.Task;
            return (0, 0L);
        });
        await started.Task.WaitAsync(Timeout);
        using var cancellation = new CancellationTokenSource();
        var initializeRan = false;
        var connect = session.ConnectAsync(_ =>
        {
            initializeRan = true;
            return Task.FromResult(0);
        }, cancellation.Token);
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => connect.WaitAsync(Timeout));
        Assert.Equal(1, factoryCalls);
        Assert.False(initializeRan);
        release.SetResult();
        await command.WaitAsync(Timeout);
    }

    [Fact]
    public async Task RunConnectAndDisconnectRemainMutuallyExclusiveUnderContention()
    {
        var active = 0;
        var maximumActive = 0;
        void EnterOperation()
        {
            var current = Interlocked.Increment(ref active);
            int observed;
            do
            {
                observed = Volatile.Read(ref maximumActive);
                if (observed >= current)
                    return;
            } while (Interlocked.CompareExchange(ref maximumActive, current, observed) != observed);
        }
        void ExitOperation() => Interlocked.Decrement(ref active);

        var firstLink = new FakeLink { OperationStarted = EnterOperation, OperationEnded = ExitOperation };
        var secondLink = new FakeLink { OperationStarted = EnterOperation, OperationEnded = ExitOperation };
        var links = new Queue<FakeLink>([firstLink, secondLink]);
        var session = new Gp32Session(() => links.Dequeue());
        await session.ConnectAsync(_ =>
        {
            EnterOperation();
            ExitOperation();
            return Task.FromResult(0);
        }).WaitAsync(Timeout);

        var commandStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseCommand = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var command = session.RunAsync(LogCommand.Info, "", async _ =>
        {
            EnterOperation();
            try
            {
                commandStarted.SetResult();
                await releaseCommand.Task;
                return (0, 0L);
            }
            finally
            {
                ExitOperation();
            }
        });
        await commandStarted.Task.WaitAsync(Timeout);
        var disconnect = session.DisconnectAsync();
        var connect = session.ConnectAsync(_ =>
        {
            EnterOperation();
            ExitOperation();
            return Task.FromResult(0);
        });
        var nextCommand = session.RunAsync(LogCommand.Ls, "", _ =>
        {
            EnterOperation();
            ExitOperation();
            return Task.FromResult((1, 1L));
        });

        releaseCommand.SetResult();
        await Task.WhenAll(new Task[] { command, disconnect, connect, nextCommand }).WaitAsync(Timeout);

        Assert.Equal(1, maximumActive);
        Assert.False(session.ConnectedGeneration is null);
        Assert.Equal(1, firstLink.DisposeCount);
    }

    [Fact]
    public async Task ExpectedGenerationRejectsSupersededWorkButUnpinnedWorkUsesNewSession()
    {
        var links = new Queue<FakeLink>([new FakeLink(), new FakeLink()]);
        var records = new List<UsbCommandRecord>();
        var session = new Gp32Session(() => links.Dequeue(), record =>
        {
            records.Add(record);
            return Task.CompletedTask;
        });
        await session.ConnectAsync(_ => Task.FromResult(0)).WaitAsync(Timeout);
        var oldGeneration = session.Generation;
        await session.DisconnectAsync().WaitAsync(Timeout);
        await session.ConnectAsync(_ => Task.FromResult(0)).WaitAsync(Timeout);
        var workInvoked = false;
        var started = false;

        var exception = await Assert.ThrowsAsync<Gp32SessionException>(() => session.RunAsync(
            LogCommand.Ls,
            "",
            _ =>
            {
                workInvoked = true;
                return Task.FromResult((0, 0L));
            },
            expectedGeneration: oldGeneration,
            onStarted: () => started = true).WaitAsync(Timeout));

        Assert.Equal(SessionFailure.Superseded, exception.Failure);
        Assert.Equal(session.Generation, exception.Generation);
        Assert.False(workInvoked);
        Assert.False(started);
        Assert.Empty(records);
        Assert.Equal(1, await session.RunAsync(LogCommand.Ls, "", _ => Task.FromResult((1, 0L)))
            .WaitAsync(Timeout));
    }

    [Fact]
    public async Task DisconnectDisposeFailureIsReturnedInsteadOfThrown()
    {
        var link = new FakeLink();
        var session = new Gp32Session(() => link);
        await session.ConnectAsync(_ => Task.FromResult(0)).WaitAsync(Timeout);
        link.DisposeFailure = new IOException("dispose failed");

        var result = await session.DisconnectAsync().WaitAsync(Timeout);

        Assert.True(result.WasConnected);
        Assert.Null(result.EndLinkError);
        Assert.Same(link.DisposeFailure, result.CloseError);
        Assert.False(session.IsConnected);
        Assert.Equal(1, link.DisposeCount);
    }

    [Fact]
    public async Task CancellationWhileWaitingDoesNotConsumeQueue()
    {
        var link = new FakeLink();
        var session = new Gp32Session(() => link);
        await session.ConnectAsync(_ => Task.FromResult(0)).WaitAsync(Timeout);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var command = session.RunAsync(LogCommand.Get, "", async _ =>
        {
            started.SetResult();
            await release.Task;
            return (1, 1L);
        });
        await started.Task.WaitAsync(Timeout);

        using var cancellation = new CancellationTokenSource();
        var cancelledWorkRan = false;
        var waitingCommand = session.RunAsync(
            LogCommand.Get,
            "",
            _ =>
            {
                cancelledWorkRan = true;
                return Task.FromResult((2, 2L));
            },
            ct: cancellation.Token);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waitingCommand.WaitAsync(Timeout));
        Assert.False(cancelledWorkRan);

        var thirdWorkRan = false;
        var thirdCommand = session.RunAsync(LogCommand.Get, "", _ =>
        {
            thirdWorkRan = true;
            return Task.FromResult((3, 3L));
        });
        Assert.False(thirdCommand.IsCompleted);
        Assert.False(thirdWorkRan);

        release.SetResult();
        await command.WaitAsync(Timeout);
        Assert.Equal(3, await thirdCommand.WaitAsync(Timeout));
        Assert.True(thirdWorkRan);
    }

    [Fact]
    public async Task AlreadyCancelledTokenOnFreeQueueDoesNotInvokeWork()
    {
        var session = new Gp32Session(() => new FakeLink());
        await session.ConnectAsync(_ => Task.FromResult(0)).WaitAsync(Timeout);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var workRan = false;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.RunAsync(
            LogCommand.Info,
            "",
            _ =>
            {
                workRan = true;
                return Task.FromResult((0, 0L));
            },
            ct: cancellation.Token).WaitAsync(Timeout));

        Assert.False(workRan);
        Assert.Equal(1, await session.RunAsync(LogCommand.Info, "", _ => Task.FromResult((1, 0L)))
            .WaitAsync(Timeout));
    }

    [Fact]
    public void SessionSourceDoesNotConfigureAwait()
    {
        var path = Path.Combine(RepoFiles.SourceRoot, "GP32.Link.Core", "Protocol", "Gp32Session.cs");
        Assert.DoesNotContain("ConfigureAwait", File.ReadAllText(path));
    }
}

internal sealed class FakeLink : IUsbLink
{
    private readonly object _diagnosticsGate = new();
    private readonly List<string> _diagnostics = [];
    private int _connectCount;
    private int _disposeCount;
    private int _eventSequence;
    private int _endLinkModeSequence;
    private int _disposeSequence;
    private int _endLinkModeThreadId;
    private int _disposeThreadId;

    public FakeLink(FakeTransport? transport = null) => Transport = transport ?? new FakeTransport();

    public FakeTransport Transport { get; }
    public Exception? ConnectFailure { get; set; }
    public Exception? WriteFailure { get; set; }
    public Exception? DisposeFailure { get; set; }
    public Action? OperationStarted { get; set; }
    public Action? OperationEnded { get; set; }
    public int ConnectCount => Volatile.Read(ref _connectCount);
    public int DisposeCount => Volatile.Read(ref _disposeCount);
    public int EndLinkModeSequence => Volatile.Read(ref _endLinkModeSequence);
    public int DisposeSequence => Volatile.Read(ref _disposeSequence);
    public int EndLinkModeThreadId => Volatile.Read(ref _endLinkModeThreadId);
    public int DisposeThreadId => Volatile.Read(ref _disposeThreadId);
    public bool IsConnected => Transport.IsConnected;
    public int ReadTimeoutMs { get => Transport.ReadTimeoutMs; set => Transport.ReadTimeoutMs = value; }
    public bool VerboseHexDump { get; set; }

    public long DiagCount
    {
        get
        {
            lock (_diagnosticsGate)
                return _diagnostics.Count;
        }
    }

    public IReadOnlyList<string> DiagSince(long start)
    {
        lock (_diagnosticsGate)
            return _diagnostics.Skip((int)Math.Clamp(start, 0, _diagnostics.Count)).ToArray();
    }

    public void Connect()
    {
        OperationStarted?.Invoke();
        try
        {
            Interlocked.Increment(ref _connectCount);
            if (ConnectFailure is not null)
                throw ConnectFailure;
        }
        finally
        {
            OperationEnded?.Invoke();
        }
    }

    public void Write(ReadOnlySpan<byte> packet)
    {
        OperationStarted?.Invoke();
        try
        {
            var sequence = Interlocked.Increment(ref _eventSequence);
            if (packet.Length > 0 && packet[0] == (byte)Gp32Command.EndLinkMode)
            {
                Volatile.Write(ref _endLinkModeSequence, sequence);
                Volatile.Write(ref _endLinkModeThreadId, Environment.CurrentManagedThreadId);
            }
            if (WriteFailure is not null)
                throw WriteFailure;
            Transport.Write(packet);
        }
        finally
        {
            OperationEnded?.Invoke();
        }
    }
    public byte[] Read() => Transport.Read();
    public IDisposable RedactReplies() => Transport.RedactReplies();
    public void Dispose()
    {
        OperationStarted?.Invoke();
        try
        {
            Interlocked.Increment(ref _disposeCount);
            Volatile.Write(ref _disposeSequence, Interlocked.Increment(ref _eventSequence));
            Volatile.Write(ref _disposeThreadId, Environment.CurrentManagedThreadId);
            if (DisposeFailure is not null)
                throw DisposeFailure;
        }
        finally
        {
            OperationEnded?.Invoke();
        }
    }

    public void AddDiagnostic(string entry)
    {
        lock (_diagnosticsGate)
            _diagnostics.Add(entry);
    }
}
