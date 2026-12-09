using CommunityToolkit.Mvvm.Input;
using GP32.Link.Core;
using GP32.Link.Core.Fxe;
using GP32.Link.Core.Logging;
using GP32.Link.Core.Protocol;
using GP32.Link.WinUI.Services;
using GP32.Link.Core.Localization;

namespace GP32.Link.WinUI.ViewModels;

public partial class MainViewModel
{
    private Gp32Session _session = null!;
    private bool _connectInProgress;
    private sealed record UsbOperationResult<T>(T Value, long BytesTransferred);
    private sealed record UsbOperationOutcome<T>(bool Success, T? Value);

    private void InitializeUsb() =>
        _session = new Gp32Session(
            () => new UsbTransport(), LogUsbCommandAsync, LogFileError);

    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    private async Task ConnectAsync()
    {
        if (_connectInProgress)
            return;

        if (IsConnected)
        {
            await DisconnectAsync();
            return;
        }

        _connectInProgress = true;
        NotifyUsbCommandsCanExecuteChanged();
        try
        {
            StatusMessage = Services.LocalizedStrings.Instance[UiKeys.Msg_Connecting];
            var initialized = await _session.ConnectAsync(async protocol =>
            {
                var info = await Task.Run(protocol.GetInfo);
                SetGp32Card(info.Capacity, await ReadSmcIdAsync(protocol));
                var path = GpPath.Normalize(Gp32CurrentPath);
                var listing = await Task.Run(() => protocol.ListDirectory(path));
                return (Info: info, Path: path, Listing: listing);
            });

            SmcInfoText = Services.LocalizedStrings.Fmt(UiKeys.Msg_SmcCapacity,
                initialized.Info.Capacity / (double)ByteUnits.MiB, initialized.Info.BytesFree / (double)ByteUnits.KiB);
            UpdateGp32Files(initialized.Listing.Entries, initialized.Path);
            StatusMessage = initialized.Listing.IsTruncated
                ? Services.LocalizedStrings.Fmt(UiKeys.Msg_Gp32ListTruncated, initialized.Path, Gp32Limits.MaxListingEntries)
                : Services.LocalizedStrings.Instance[UiKeys.Msg_Connected];
            IsConnected = true;
            IsOfflineMode = false;
            NotifyUsbCommandsCanExecuteChanged();
        }
        catch (Exception ex)
        {
            // A published session must be detached before the VM reports the link offline.
            if (_session.IsConnected)
            {
                try
                {
                    var disconnect = await _session.DisconnectAsync();
                    if (disconnect.EndLinkError is { } endLinkError)
                        LogFileError(endLinkError);
                    if (disconnect.CloseError is { } closeError)
                        LogFileError(closeError);
                }
                catch (Exception disconnectError)
                {
                    LogFileError(disconnectError);
                }
            }

            IsConnected = false;
            IsOfflineMode = true;
            ClearGp32Card();
            LoadMockGp32();
            StatusMessage = ErrorText.Status(ex);
            NotifyUsbCommandsCanExecuteChanged();
        }
        finally
        {
            _connectInProgress = false;
            NotifyUsbCommandsCanExecuteChanged();
        }
    }

    private async Task<DisconnectResult> DisconnectAsync(bool showStatus = true)
    {
        var result = await _session.DisconnectAsync();
        _gp32Refresh.Invalidate();
        ApplyLinkClosedUi(null);
        if (!showStatus)
            return result;

        var error = result.EndLinkError ?? result.CloseError;
        StatusMessage = error is null
            ? Services.LocalizedStrings.Instance[UiKeys.Msg_Disconnected]
            : Services.LocalizedStrings.Fmt(UiKeys.Msg_DisconnectedIncomplete, ErrorText.Reason(error));
        return result;
    }

    private async Task<UsbOperationOutcome<T>> ExecuteUsbOperationAsync<T>(
        LogCommand command,
        string path,
        string? startMessage,
        Func<Gp32Protocol, Task<UsbOperationResult<T>>> work,
        Func<bool>? isCurrent = null)
    {
        var gen = _session.ConnectedGeneration;
        if (gen is null)
        {
            if (isCurrent?.Invoke() != false)
                StatusMessage = Services.LocalizedStrings.Instance[UiKeys.Msg_NotConnected];
            return new UsbOperationOutcome<T>(false, default);
        }

        try
        {
            var value = await RunUsbAsync(command, path, work, startMessage, gen.Value, isCurrent);
            if (_session.ConnectedGeneration != gen || isCurrent?.Invoke() == false)
                return new UsbOperationOutcome<T>(false, default);
            return new UsbOperationOutcome<T>(true, value);
        }
        catch (Gp32SessionException ex) when (ex.Failure == SessionFailure.LinkLost)
        {
            ApplyLinkClosedUi(ex, isCurrent?.Invoke() != false);
            return new UsbOperationOutcome<T>(false, default);
        }
        catch (Gp32SessionException ex) when (ex.Failure == SessionFailure.NotConnected)
        {
            if (isCurrent?.Invoke() != false)
                StatusMessage = Services.LocalizedStrings.Instance[UiKeys.Msg_NotConnected];
            return new UsbOperationOutcome<T>(false, default);
        }
        catch (Gp32SessionException ex) when (ex.Failure == SessionFailure.Superseded)
        {
            return new UsbOperationOutcome<T>(false, default);
        }
        catch (FxeException ex)
        {
            if (isCurrent?.Invoke() != false)
                StatusMessage = $"{LogCommandNames.Wire(command)}: {ErrorText.Status(ex)}";
            return new UsbOperationOutcome<T>(false, default);
        }
        catch (Exception ex)
        {
            if (isCurrent?.Invoke() != false)
                StatusMessage = $"{LogCommandNames.Wire(command)}: {ErrorText.Reason(ex)}";
            return new UsbOperationOutcome<T>(false, default);
        }
    }

    private async Task<T> RunUsbAsync<T>(
        LogCommand command,
        string path,
        Func<Gp32Protocol, Task<UsbOperationResult<T>>> work,
        string? startMessage,
        long expectedGeneration,
        Func<bool>? isCurrent,
        bool log = true)
    {
        return await _session.RunAsync(command, path, async protocol =>
        {
            var result = await work(protocol);
            return (result.Value, result.BytesTransferred);
        }, log, expectedGeneration, onStarted: startMessage is not null
            ? () => { if (isCurrent?.Invoke() != false) StatusMessage = UiMessageSanitizer.SanitizeText(startMessage); }
            : null);
    }

    private void ApplyLinkClosedUi(Exception? cause, bool writeStatus = true)
    {
        if (!IsConnected && !_session.IsConnected)
            return;

        IsConnected = false;
        IsOfflineMode = true;
        ClearGp32Card();
        LoadMockGp32();
        _gp32Refresh.Invalidate();
        if (writeStatus)
        {
            var cancellation = cause is OperationCanceledException
                ? cause
                : cause?.InnerException as OperationCanceledException;
            StatusMessage = cancellation is not null
                ? Services.LocalizedStrings.Instance[UiKeys.Xfer_CancelledNoCopy]
                : cause is null
                    ? Services.LocalizedStrings.Instance[UiKeys.Msg_Disconnected]
                    : ErrorText.Status(cause);
        }
        NotifyUsbCommandsCanExecuteChanged();
    }

    private void NotifyUsbCommandsCanExecuteChanged()
    {
        ConnectCommand.NotifyCanExecuteChanged();
        GetInfoCommand.NotifyCanExecuteChanged();
        GetIdsCommand.NotifyCanExecuteChanged();
        EndLinkCommand.NotifyCanExecuteChanged();
        MkDirCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
        RunFileCommand.NotifyCanExecuteChanged();
        RefreshGp32Command.NotifyCanExecuteChanged();
        UploadCommand.NotifyCanExecuteChanged();
        DownloadCommand.NotifyCanExecuteChanged();
        SyncCommand.NotifyCanExecuteChanged();
    }
}
