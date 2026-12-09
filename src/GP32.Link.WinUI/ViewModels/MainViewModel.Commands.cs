using System.Diagnostics;
using CommunityToolkit.Mvvm.Input;
using GP32.Link.Core;
using GP32.Link.Core.Logging;
using GP32.Link.Core.Protocol;
using Microsoft.UI.Xaml.Controls;
using GP32.Link.Core.Localization;

namespace GP32.Link.WinUI.ViewModels;

public partial class MainViewModel
{
    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    private async Task GetInfoAsync()
    {
        var outcome = await ExecuteUsbOperationAsync(
            command: LogCommand.Info,
            path: Gp32CurrentPath,
            startMessage: Services.LocalizedStrings.Instance[UiKeys.Msg_ReadingSmc],
            work: async protocol =>
            {
                var info = await Task.Run(protocol.GetInfo);
                return new UsbOperationResult<SmcInfo>(info, 0);
            });

        if (!outcome.Success || outcome.Value is null)
            return;

        var info = outcome.Value;
        SmcInfoText = Services.LocalizedStrings.Fmt(UiKeys.Msg_SmcCapacity2,
            info.Capacity / (double)ByteUnits.MiB, info.BytesFree / (double)ByteUnits.KiB);
        StatusMessage = Services.LocalizedStrings.Instance[UiKeys.Msg_SmcUpdated];
    }

    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    private async Task GetIdsAsync()
    {
        var outcome = await ExecuteUsbOperationAsync(
            command: LogCommand.Ids,
            path: Gp32CurrentPath,
            startMessage: Services.LocalizedStrings.Instance[UiKeys.Msg_ReadingIds],
            work: async protocol =>
            {
                var ids = await Task.Run(protocol.GetIds);
                return new UsbOperationResult<Gp32Ids>(ids, 0);
            });

        if (!outcome.Success || outcome.Value is null)
            return;

        StatusMessage = Services.LocalizedStrings.Fmt(UiKeys.Msg_PduId, outcome.Value.PduId, outcome.Value.User);
    }

    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    private async Task EndLinkAsync()
    {
        if (_session.ConnectedGeneration is null)
        {
            StatusMessage = Services.LocalizedStrings.Instance[UiKeys.Msg_NotConnected];
            return;
        }

        StatusMessage = Services.LocalizedStrings.Instance[UiKeys.Msg_EndingLink];
        var stopwatch = Stopwatch.StartNew();
        var result = await DisconnectAsync(showStatus: false);
        stopwatch.Stop();
        await WriteTransferLineAsync(
            LogCommand.EndLink, "", 0,
            result.EndLinkError is { } endLinkError
                ? LogOutcome.Error(endLinkError.Message)
                : LogOutcome.Ok(),
            stopwatch.Elapsed);
        var error = result.EndLinkError ?? result.CloseError;
        StatusMessage = error is null
            ? Services.LocalizedStrings.Instance[UiKeys.Msg_LinkEnded]
            : Services.LocalizedStrings.Fmt(UiKeys.Msg_DisconnectedIncomplete, Services.ErrorText.Reason(error));
    }

    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    private async Task MkDirAsync()
    {
        var dialog = new ContentDialog
        {
            Title = Services.LocalizedStrings.Instance[UiKeys.Dlg_NewFolderTitle],
            PrimaryButtonText = Services.LocalizedStrings.Instance[UiKeys.Dlg_Create],
            CloseButtonText = Services.LocalizedStrings.Instance[UiKeys.Dlg_Cancel],
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = App.MainWindowRef!.Content.XamlRoot
        };
        var tb = new TextBox
        {
            PlaceholderText = Services.LocalizedStrings.Instance[UiKeys.Dlg_NewFolderPlaceholder],
            Text = GP32.Link.Core.Sync.Gp32Names.DefaultNewFolderName
        };
        dialog.Content = tb;
        if (await Services.TransferDialogs.ShowAsync(dialog) != ContentDialogResult.Primary) return;
        var name = tb.Text.Trim();
        if (!GP32.Link.Core.Sync.Gp32Names.IsValid83(name, isDirectory: true))
        {
            StatusMessage = Services.LocalizedStrings.Instance[UiKeys.Msg_InvalidFolderName];
            return;
        }

        var path = GpPath.Combine(Gp32CurrentPath, name);
        var mkdir = await ExecuteUsbOperationAsync(
            command: LogCommand.Mkdir,
            path: path,
            startMessage: Services.LocalizedStrings.Fmt(UiKeys.Msg_MkdirStart, name),
            work: async protocol =>
            {
                await Task.Run(() => protocol.MkDir(path));
                return new UsbOperationResult<bool>(true, 0);
            });

        if (!mkdir.Success)
            return;

        StatusMessage = Services.LocalizedStrings.Fmt(UiKeys.Msg_MkdirDone, name);
        await RefreshGp32Async();
    }

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private async Task DeleteAsync()
    {
        if (SelectedGp32File is not { IsParentEntry: false } item) return;

        var dialog = new ContentDialog
        {
            Title = Services.LocalizedStrings.Instance[item.IsDirectory ? UiKeys.Dlg_DeleteDirTitle : UiKeys.Dlg_DeleteFileTitle],
            Content = item.IsDirectory
                ? Services.LocalizedStrings.Fmt(UiKeys.Dlg_DeleteDirBody, item.Name)
                : Services.LocalizedStrings.Fmt(UiKeys.Dlg_DeleteFileBody, item.Name),
            PrimaryButtonText = Services.LocalizedStrings.Instance[UiKeys.Dlg_Delete],
            CloseButtonText = Services.LocalizedStrings.Instance[UiKeys.Dlg_Cancel],
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = App.MainWindowRef!.Content.XamlRoot
        };
        if (await Services.TransferDialogs.ShowAsync(dialog) != ContentDialogResult.Primary)
            return;

        var command = item.IsDirectory ? LogCommand.Rmdir : LogCommand.Rm;
        var deletion = await ExecuteUsbOperationAsync(
            command: command,
            path: item.FullPath,
            startMessage: Services.LocalizedStrings.Fmt(UiKeys.Msg_DeleteStart, item.Name),
            work: async protocol =>
            {
                if (item.IsDirectory)
                    await Task.Run(() => protocol.RmDir(item.FullPath));
                else
                    await Task.Run(() => protocol.RmFile(item.FullPath));

                return new UsbOperationResult<bool>(true, 0);
            });

        if (!deletion.Success)
            return;

        StatusMessage = Services.LocalizedStrings.Fmt(UiKeys.Msg_DeletedGp32, item.Name);
        await RefreshGp32Async();
    }

    private bool CanDelete() => CanStartOperation() && SelectedGp32File is { IsParentEntry: false };

    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    private async Task RunFileAsync()
    {
        var pane = ActivePane;
        var item = pane == FilePane.Pc ? SelectedPcFile : SelectedGp32File;
        if (item is null || item.IsDirectory || item.IsParentEntry)
        {
            StatusMessage = Services.LocalizedStrings.Instance[UiKeys.Msg_RunNeedsFile];
            return;
        }

        if (item.SizeBytes > Gp32Limits.MaxExecutableSize)
        {
            StatusMessage = Services.LocalizedStrings.Fmt(UiKeys.Msg_RunTooLarge, item.Name);
            return;
        }

        ProgressValue = 0;
        var progressTicket = _progress.Begin();
        try
        {
            // Progress captures the UI context before the blocking protocol calls move to a worker.
            var progress = new Progress<long>(bytes =>
            {
                if (_progress.IsCurrent(progressTicket))
                    ProgressValue = item.SizeBytes > 0 ? bytes * 100.0 / item.SizeBytes : 0;
            });
            var run = await ExecuteUsbOperationAsync(
                command: LogCommand.Run,
                path: item.FullPath,
                startMessage: Services.LocalizedStrings.Fmt(UiKeys.Msg_RunStart, item.Name),
                work: async protocol =>
                {
                    if (pane == FilePane.Pc)
                    {
                        await Task.Run(() => protocol.RunFile(item.FullPath));
                        return new UsbOperationResult<bool>(true, 0);
                    }

                    var initialCapacity = (int)Math.Clamp(item.SizeBytes, 0L,
                        Math.Min(Gp32Limits.MaxExecutableSize, (long)int.MaxValue));
                    using var data = new MemoryStream(initialCapacity);
                    await Task.Run(() => protocol.GetFileAsync(
                        item.FullPath, data, progress, maxSize: Gp32Limits.MaxExecutableSize));
                    var bytesTransferred = data.Length;
                    // Executing an FXE read from the card on real GP32 hardware is unverified.
                    await Task.Run(() => protocol.RunFileBytes(data.ToArray()));
                    return new UsbOperationResult<bool>(true, bytesTransferred);
                });

            if (run.Success)
            {
                _progress.Invalidate();
                StatusMessage = Services.LocalizedStrings.Fmt(UiKeys.Msg_RunSent, item.Name);
            }
        }
        finally
        {
            _progress.Invalidate();
            ProgressValue = 0;
        }
    }
}
