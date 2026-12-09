using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GP32.Link.Core.Logging;
using GP32.Link.Core.Protocol;
using GP32.Link.Core.Sync;
using GP32.Link.Core.Ui;
using GP32.Link.WinUI.Services;
using Microsoft.UI.Xaml;
using GP32.Link.Core.Localization;

namespace GP32.Link.WinUI.ViewModels;

public enum TransferKind { Upload, Download, Sync }

// Copying many items between the PC and the SMC (upload, download) and the machinery they share with the synchronisation.
public partial class MainViewModel
{
    private CancellationTokenSource? _batchCts;
    private readonly LatestOperation _progress = new();
    private IReadOnlyList<FileDisplayItem> _pcSelection = [];
    private IReadOnlyList<FileDisplayItem> _gp32Selection = [];

    /// <summary>True while an upload, download or synchronisation runs: the commands that would disturb it are off.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UploadCommand))]
    [NotifyCanExecuteChangedFor(nameof(DownloadCommand))]
    [NotifyCanExecuteChangedFor(nameof(SyncCommand))]
    [NotifyCanExecuteChangedFor(nameof(ConnectCommand))]
    [NotifyCanExecuteChangedFor(nameof(GetInfoCommand))]
    [NotifyCanExecuteChangedFor(nameof(GetIdsCommand))]
    [NotifyCanExecuteChangedFor(nameof(MkDirCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand))]
    [NotifyCanExecuteChangedFor(nameof(RunFileCommand))]
    [NotifyCanExecuteChangedFor(nameof(EndLinkCommand))]
    [NotifyCanExecuteChangedFor(nameof(RefreshGp32Command))]
    [NotifyCanExecuteChangedFor(nameof(NavigatePcCommand))]
    [NotifyCanExecuteChangedFor(nameof(NavigateGp32Command))]
    [NotifyCanExecuteChangedFor(nameof(PcFilesOpenCommand))]
    [NotifyCanExecuteChangedFor(nameof(Gp32FilesOpenCommand))]
    private bool _isBatchRunning;

    partial void OnIsBatchRunningChanged(bool value)
    {
        OnPropertyChanged(nameof(BatchCancelVisibility));
        NotifyDetailsCommands();
    }

    public Visibility BatchCancelVisibility => IsBatchRunning ? Visibility.Visible : Visibility.Collapsed;

    private bool CanStartOperation() => !IsBatchRunning && !_connectInProgress;

    private IUsbSession CreateBoundUsbSession()
    {
        var generation = _session.ConnectedGeneration;
        if (generation is null)
            throw new Gp32SessionException(SessionFailure.NotConnected, "The GP32 is not connected.");
        return new BoundUsbSession(_session, generation.Value, exception => ApplyLinkClosedUi(exception));
    }

    private sealed class BoundUsbSession(
        Gp32Session session, long generation, Action<Exception?> applyLinkClosedUi) : IUsbSession
    {
        public async Task<T> RunAsync<T>(
            LogCommand command, string path, bool log,
            Func<Gp32Protocol, Task<(T Value, long Bytes)>> work)
        {
            try
            {
                return await session.RunAsync(
                    command, path, work, log, expectedGeneration: generation);
            }
            catch (Gp32SessionException ex)
            {
                if (ex.Failure == SessionFailure.LinkLost)
                    applyLinkClosedUi(ex);
                throw new SyncAbortException(ErrorText.Reason(ex), ex);
            }
        }
    }

    /// <summary>Called by the window when the selection of a list changes (the list is multi-select).</summary>
    public void SetSelection(FilePane pane, IEnumerable<FileDisplayItem> items)
    {
        var selected = items.Where(i => !i.IsParentEntry).ToList();
        if (pane == FilePane.Pc)
            _pcSelection = selected;
        else
            _gp32Selection = selected;
    }

    private IReadOnlyList<FileDisplayItem> SelectionOf(FilePane pane)
    {
        var list = pane == FilePane.Pc ? _pcSelection : _gp32Selection;
        if (list.Count > 0)
            return list;

        var single = pane == FilePane.Pc ? SelectedPcFile : SelectedGp32File;
        return single is { IsParentEntry: false } ? [single] : [];
    }

    [RelayCommand]
    private void CancelBatch()
    {
        if (_batchCts is not { IsCancellationRequested: false } cts)
            return;

        cts.Cancel();
        StatusMessage = LocalizedStrings.Instance[UiKeys.Xfer_Cancelling];
        LogLocalized(UiKeys.Log_XferCancelRequested);
    }

    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    private async Task UploadAsync()
    {
        var items = SelectionOf(FilePane.Pc);
        if (items.Count == 0)
        {
            StatusMessage = LocalizedStrings.Instance[UiKeys.Msg_SelectPc];
            return;
        }

        if (!IsConnected)
        {
            StatusMessage = LocalizedStrings.Instance[UiKeys.Msg_NotConnected];
            return;
        }

        await RunBatchAsync((ct, ticket) => TransferAsync(TransferKind.Upload, items, ct, ticket));
    }

    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    private async Task DownloadAsync()
    {
        var items = SelectionOf(FilePane.Gp32);
        if (items.Count == 0)
        {
            StatusMessage = LocalizedStrings.Instance[UiKeys.Msg_SelectGp32];
            return;
        }

        if (!IsConnected)
        {
            StatusMessage = LocalizedStrings.Instance[UiKeys.Msg_NotConnected];
            return;
        }

        await RunBatchAsync((ct, ticket) => TransferAsync(TransferKind.Download, items, ct, ticket));
    }

    /// <summary>Runs a long job with the commands disabled, a Cancel button and a progress bar, whatever happens inside.</summary>
    private async Task RunBatchAsync(Func<CancellationToken, long, Task> job)
    {
        if (IsBatchRunning)
            return;

        using var cts = new CancellationTokenSource();
        _batchCts = cts;
        var progressTicket = _progress.Begin();
        IsBatchRunning = true;
        ProgressValue = 0;
        try
        {
            await job(cts.Token, progressTicket);
        }
        catch (OperationCanceledException)
        {
            _progress.Invalidate();
            StatusMessage = LocalizedStrings.Instance[UiKeys.Xfer_CancelledNoCopy];
        }
        catch (Exception ex)
        {
            _progress.Invalidate();
            StatusMessage = UiMessageSanitizer.SanitizeText(ErrorText.Status(ex));
            LogLocalized(UiKeys.Log_XferError, UiMessageSanitizer.SanitizeText(ex.Message));
        }
        finally
        {
            _progress.Invalidate();
            _batchCts = null;
            IsBatchRunning = false;
            ProgressValue = 0;
        }
    }

    /// <summary>Copies the selected files and folders (with their content) from one side to the other.</summary>
    private async Task TransferAsync(
        TransferKind kind, IReadOnlyList<FileDisplayItem> items, CancellationToken ct, long progressTicket)
    {
        var from = kind == TransferKind.Upload ? Side.Pc : Side.Smc;
        var usb = CreateBoundUsbSession();
        var (pcStore, smcStore) = CreateStores(usb);
        ISyncStore sourceStore = from == Side.Pc ? pcStore : smcStore;
        ISyncStore targetStore = from == Side.Pc ? smcStore : pcStore;
        var smcDirectory = GpPath.ToRelative(Gp32CurrentPath);
        var sourceDirectory = from == Side.Pc ? "" : smcDirectory;
        var targetDirectory = from == Side.Pc ? smcDirectory : "";
        StatusMessage = LocalizedStrings.Instance[UiKeys.Xfer_Preparing];

        var roots = new List<TransferRoot>();
        var source = new SyncTree();
        var target = new SyncTree();
        try
        {
            var usedNames = items.Where(i => i.IsDirectory).Select(i => i.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var item in items)
            {
                var sourcePath = TreeWalker.Join(sourceDirectory, item.Name);
                var targetName = from == Side.Pc && !item.IsDirectory
                    ? Gp32Names.ToUnique83(item.Name, usedNames)
                    : item.Name;
                if (targetName is null)
                {
                    LogLocalized(UiKeys.Log_XferNameCollision, item.Name);
                    continue;
                }

                if (!string.Equals(targetName, item.Name, StringComparison.Ordinal))
                    LogLocalized(UiKeys.Log_XferRenamed, item.Name, targetName);

                roots.Add(new TransferRoot(sourcePath, TreeWalker.Join(targetDirectory, targetName), item.IsDirectory));
                source.Add(new SyncNode(sourcePath, item.IsDirectory, item.IsDirectory ? 0 : item.SizeBytes, from == Side.Pc ? item.Date : null));
            }

            foreach (var root in roots.Where(r => r.IsDirectory && !source.IsCollision(r.SourcePath)))
                await ScanAsync(sourceStore, root.SourcePath, source, ct);

            await ScanAsync(targetStore, targetDirectory, target, ct, recursive: false);
            foreach (var root in roots.Where(r => r.IsDirectory && !source.IsCollision(r.SourcePath)
                                                  && !target.IsCollision(r.TargetPath)
                                                  && target.Get(r.TargetPath) is { IsDirectory: true }))
                await ScanAsync(targetStore, root.TargetPath, target, ct);
        }
        catch (Exception ex) when (ex is SyncAbortException or IncompleteListingException or SyncLimitException)
        {
            _progress.Invalidate();
            await ReportScanFailureAsync(ex);
            return;
        }

        var plan = SyncPlanner.PlanTransfer(from, roots, source, target);
        await ExecutePlanAsync(kind, plan, pcStore, smcStore, PcCurrentPath, ct, progressTicket);
    }

    // The stores read and write what passes through to learn the icons of the .fxe files on the SMC.
    private (LocalFileStore Pc, Gp32SyncStore Smc) CreateStores(IUsbSession usb) =>
        (new LocalFileStore(PcCurrentPath, PcRecycleBin.Delete),
         new Gp32SyncStore(usb, (path, data) => RememberGp32Header(GpPath.ToWire(path, isDirectory: false), data)));

    // Directory listings on the PC run on the thread pool; those on the SMC already wait on the USB queue.
    private static Task ScanAsync(ISyncStore store, string directory, SyncTree into, CancellationToken ct, bool recursive = true) =>
        store is LocalFileStore
            ? Task.Run(() => TreeWalker.ScanAsync(store, directory, ct, into, recursive), ct)
            : TreeWalker.ScanAsync(store, directory, ct, into, recursive);

    /// <summary>Runs a plan, then shows how it went: status bar, Log, transfers.log, and a dialog if a file was lost.</summary>
    private async Task ExecutePlanAsync(
        TransferKind kind, SyncPlan plan, ISyncStore pc, ISyncStore smc, string label, CancellationToken ct,
        long progressTicket)
    {
        if (plan.Steps.Count == 0)
        {
            _progress.Invalidate();
            StatusMessage = LocalizedStrings.Instance[UiKeys.Xfer_NothingToDo];
            return;
        }

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var progress = new Progress<SyncProgress>(p =>
        {
            if (!_progress.IsCurrent(progressTicket))
                return;
            ProgressValue = p.Fraction * 100;
            if (p.Index < p.Total)
                StatusMessage = LocalizedStrings.Fmt(UiKeys.Xfer_Progress, KindLabel(kind), p.Index + 1, p.Total,
                    UiMessageSanitizer.SanitizeText(p.Path));
        });

        var report = await new SyncRunner(pc, smc).RunAsync(plan, new DialogConflictResolver(), progress, LogTransferEvent, ct);
        stopwatch.Stop();
        _progress.Invalidate();

        await RefreshPcFilesAsync();
        if (IsConnected)
            await RefreshGp32Async();

        var summary = LocalizedStrings.Fmt(UiKeys.Xfer_Summary,
            report.Copied, report.Overwritten, report.Skipped, report.Ignored,
            report.DeletedFiles + report.DeletedDirectories, report.Failures.Count + report.Lost.Count,
            report.MadeDirectories);
        var (key, detail) = report switch
        {
            { Aborted: { } why } => (UiKeys.Xfer_Aborted, why),
            { Cancelled: true } => (UiKeys.Xfer_Cancelled, summary),
            _ => (UiKeys.Xfer_Done, summary),
        };
        detail = UiMessageSanitizer.SanitizeText(detail);
        StatusMessage = LocalizedStrings.Fmt(key, KindLabel(kind), detail);
        LogLocalized(key, KindLabel(kind), detail);
        if (report.Aborted is not null)
            LogLocalized(UiKeys.Xfer_Summary, report.Copied, report.Overwritten, report.Skipped, report.Ignored,
                report.DeletedFiles + report.DeletedDirectories, report.Failures.Count + report.Lost.Count,
                report.MadeDirectories);

        if (kind == TransferKind.Sync || plan.Steps.Count > 1)
            await WriteTransferLineAsync(
                KindCommand(kind), label, report.BytesCopied,
                report.IsClean ? LogOutcome.Ok(summary) : LogOutcome.Incomplete(summary), stopwatch.Elapsed);

        if (report.Lost.Count > 0)
        {
            var lostPaths = string.Join(", ", report.Lost.Select(l => UiMessageSanitizer.SanitizeText(l.Path)));
            await TransferDialogs.ShowMessageAsync(
                LocalizedStrings.Instance[UiKeys.Xfer_LostTitle],
                LocalizedStrings.Fmt(UiKeys.Xfer_LostBody, UiMessageSanitizer.SanitizeText(lostPaths)));
        }
    }

    private static string KindLabel(TransferKind kind) => LocalizedStrings.Instance[kind switch
    {
        TransferKind.Upload => UiKeys.Xfer_KindUpload,
        TransferKind.Download => UiKeys.Xfer_KindDownload,
        _ => UiKeys.Xfer_KindSync,
    }];

    private static LogCommand KindCommand(TransferKind kind)
    {
        switch (kind)
        {
            case TransferKind.Upload:
                return LogCommand.Upload;
            case TransferKind.Download:
                return LogCommand.Download;
            case TransferKind.Sync:
                return LogCommand.Sync;
        }

        throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown transfer kind.");
    }

    // Copies are already in the log as put/get lines; what happens on the PC or is decided by the job is not.
    private void LogTransferEvent(SyncEvent e)
    {
        var path = UiMessageSanitizer.SanitizeText(e.Path);
        var detail = UiMessageSanitizer.SanitizeText(e.Detail);
        switch (e.Kind)
        {
            case SyncEventKind.Overwritten:
                LogLocalized(UiKeys.Log_XferOverwritten, path);
                break;
            case SyncEventKind.Skipped:
                LogLocalized(e.Skip!.Value switch
                {
                    SkipReason.SameSize => UiKeys.Log_XferSkippedSame,
                    SkipReason.Kept => UiKeys.Log_XferKept,
                }, path);
                break;
            case SyncEventKind.Ignored:
                LogLocalized(e.Ignore!.Value switch
                {
                    IgnoreReason.NotDos83 => UiKeys.Log_XferIgnoredName,
                    IgnoreReason.PathTooLong => UiKeys.Log_XferIgnoredLong,
                    IgnoreReason.TypeMismatch => UiKeys.Log_XferIgnoredType,
                    IgnoreReason.NotValidOnPc => UiKeys.Log_XferIgnoredPcName,
                    IgnoreReason.CaseCollision => UiKeys.Log_XferIgnoredCaseClash,
                }, path);
                break;
            case SyncEventKind.MadeDirectory when e.Side == Side.Pc:
                LogLocalized(UiKeys.Log_XferMadeDirectoryPc, path);
                break;
            case SyncEventKind.Deleted or SyncEventKind.DeletedDirectory when e.Side == Side.Pc:
                LogLocalized(UiKeys.Log_XferDeletedPc, path);
                break;
            case SyncEventKind.Failed:
                if (e.Failure == FailureReason.ParentFolderFailed)
                    LogLocalized(UiKeys.Log_XferFailedParent, path);
                else if (e.Failure == FailureReason.NotEnoughSpace)
                    LogLocalized(UiKeys.Log_XferFailedSpace, path);
                else if (e.Failure == FailureReason.TargetProtected)
                    LogLocalized(UiKeys.Log_XferFailedProtected, path);
                else
                    LogLocalized(UiKeys.Log_XferFailed, path, detail);
                break;
            case SyncEventKind.Lost:
                LogLocalized(UiKeys.Log_XferLost, path, detail);
                break;
        }
    }

    private async Task ReportScanFailureAsync(Exception ex)
    {
        var loc = LocalizedStrings.Instance;
        if (ex is not SyncAbortException
            { InnerException: Gp32SessionException { Failure: SessionFailure.LinkLost } })
            StatusMessage = ex is SyncAbortException
                ? UiMessageSanitizer.SanitizeText(ErrorText.Status(ex))
                : loc[UiKeys.Xfer_ScanFailed];
        LogLocalized(UiKeys.Log_XferScanFailed, UiMessageSanitizer.SanitizeText(ex.Message));
        var body = ex switch
        {
            IncompleteListingException incomplete => LocalizedStrings.Fmt(
                UiKeys.Sync_ErrIncomplete, UiMessageSanitizer.SanitizeText(incomplete.Directory),
                Gp32Limits.MaxListingEntries),
            SyncLimitException => LocalizedStrings.Fmt(UiKeys.Sync_ErrLimit, TreeWalker.MaxNodes, TreeWalker.MaxDepth),
            _ => null,
        };
        if (body is not null)
            await TransferDialogs.ShowMessageAsync(loc[UiKeys.Xfer_ScanFailed], body);
    }
}
