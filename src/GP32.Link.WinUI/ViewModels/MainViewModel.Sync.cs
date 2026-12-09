using CommunityToolkit.Mvvm.Input;
using GP32.Link.Core.Sync;
using GP32.Link.WinUI.Services;
using GP32.Link.Core.Localization;

namespace GP32.Link.WinUI.ViewModels;

// Synchronisation of the SMC with the folder open in the PC panel.
public partial class MainViewModel
{
    private const int MaxPreviewLines = 1000;
    private const int MaxConfirmSamples = 8;

    // A second F11 while a dialog of the synchronisation is open would queue another dialog behind it.
    private bool _syncDialogOpen;

    /// <summary>
    /// Opens the synchronisation dialog, or the page that explains how to get there when the GP32 is not
    /// connected or the PC folder is neither empty nor shaped like an SMC.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    private async Task SyncAsync()
    {
        if (IsBatchRunning || _syncDialogOpen)
            return;

        _syncDialogOpen = true;
        string folder;
        SyncDialogChoice? choice;
        try
        {
            (folder, choice) = await AskSyncChoiceAsync();
        }
        finally
        {
            _syncDialogOpen = false;
        }

        if (choice is not null)
            await RunBatchAsync((ct, ticket) => SyncJobAsync(folder, choice, ct, ticket));
    }

    private async Task<(string Folder, SyncDialogChoice? Choice)> AskSyncChoiceAsync()
    {
        var folder = PcCurrentPath;
        var check = await Task.Run(() => SyncFolderCheck.Evaluate(folder));
        if (!IsConnected || !check.IsValid)
        {
            LogLocalized(UiKeys.Log_SyncNotReady,
                LocalizedStrings.Instance[IsConnected ? UiKeys.Sync_StateConnected : UiKeys.Sync_StateNotConnected],
                TransferDialogs.FolderState(check));
            await TransferDialogs.ShowSyncInstructionsAsync(IsConnected, check);
            return (folder, null);
        }

        return (folder, await TransferDialogs.ShowSyncOptionsAsync(UiMessageSanitizer.SanitizeText(folder)));
    }

    private async Task SyncJobAsync(string folder, SyncDialogChoice choice, CancellationToken ct, long progressTicket)
    {
        var loc = LocalizedStrings.Instance;
        var usb = CreateBoundUsbSession();
        var (pcStore, smcStore) = CreateStores(usb);
        var modeNameKey = choice.Mode switch
        {
            SyncMode.Union => UiKeys.Sync_ModeNameUnion,
            SyncMode.MirrorToPc => UiKeys.Sync_ModeNameMirrorToPc,
            SyncMode.MirrorToSmc => UiKeys.Sync_ModeNameMirrorToSmc,
        };
        LogLocalized(UiKeys.Log_SyncStart, UiMessageSanitizer.SanitizeText(folder), loc[modeNameKey],
            loc[choice.SkipSameSize ? UiKeys.Xfer_Yes : UiKeys.Xfer_No], loc[choice.Preview ? UiKeys.Xfer_Yes : UiKeys.Xfer_No]);

        var pcTree = new SyncTree();
        var smcTree = new SyncTree();
        try
        {
            StatusMessage = loc[UiKeys.Sync_ScanningPc];
            await ScanAsync(pcStore, "", pcTree, ct);
            StatusMessage = loc[UiKeys.Sync_ScanningSmc];
            await ScanAsync(smcStore, "", smcTree, ct);
        }
        catch (Exception ex) when (ex is SyncAbortException or IncompleteListingException or SyncLimitException)
        {
            _progress.Invalidate();
            await ReportScanFailureAsync(ex);
            return;
        }

        SyncPlan plan;
        try
        {
            plan = SyncPlanner.PlanSync(choice.Mode, pcTree, smcTree, new SyncOptions(choice.SkipSameSize));
        }
        catch (SyncPlanException)
        {
            var key = choice.Mode == SyncMode.MirrorToSmc ? UiKeys.Sync_ErrEmptyPc : UiKeys.Sync_ErrEmptySmc;
            StatusMessage = loc[UiKeys.Sync_Refused];
            LogLocalized(UiKeys.Log_SyncRefused, loc[key]);
            await TransferDialogs.ShowMessageAsync(loc[UiKeys.Sync_Refused], loc[key]);
            return;
        }

        LogLocalized(UiKeys.Log_SyncPlan, plan.Copies, plan.Conflicts, plan.MakeDirectories,
            plan.FilesToDelete, plan.DirectoriesToDelete, plan.Skips, plan.Ignores);

        if (choice.Preview)
        {
            LogPlan(plan);
            _progress.Invalidate();
            StatusMessage = loc[UiKeys.Sync_PreviewDone];
            return;
        }

        if (plan.HasDeletions)
        {
            var samples = plan.Steps.OfType<DeleteStep>().Take(MaxConfirmSamples)
                .Select(d => UiMessageSanitizer.SanitizeText(d.Path)).ToList();
            if (!await TransferDialogs.ConfirmMirrorAsync(choice.Mode, plan, samples))
            {
                StatusMessage = loc[UiKeys.Sync_Cancelled];
                LogLocalized(UiKeys.Log_SyncNotConfirmed);
                return;
            }
        }

        await ExecutePlanAsync(TransferKind.Sync, plan, pcStore, smcStore, folder, ct, progressTicket);
    }

    private void LogPlan(SyncPlan plan)
    {
        foreach (var step in plan.Steps.Take(MaxPreviewLines))
        {
            var (key, args) = DescribeStep(step);
            LogLocalized(key, args.Select(a => a is string text ? UiMessageSanitizer.SanitizeText(text) : a).ToArray());
        }

        if (plan.Steps.Count > MaxPreviewLines)
            LogLocalized(UiKeys.Log_PlanMore, plan.Steps.Count - MaxPreviewLines);
    }

    private static (string Key, object[] Args) DescribeStep(SyncStep step) => step switch
    {
        MakeDirectoryStep make => (make.On == Side.Smc ? UiKeys.Log_PlanMakeDirSmc : UiKeys.Log_PlanMakeDirPc, [make.Path]),
        DeleteStep delete => (delete.On == Side.Smc ? UiKeys.Log_PlanDeleteSmc : UiKeys.Log_PlanDeletePc, [delete.Path]),
        CopyStep copy => (copy.From == Side.Pc ? UiKeys.Log_PlanCopyToSmc : UiKeys.Log_PlanCopyToPc, [copy.Path, FormatSize(copy.Size)]),
        ConflictStep conflict => (UiKeys.Log_PlanConflict, [conflict.Path]),
        SkipStep skip => (skip.Reason switch
        {
            SkipReason.SameSize => UiKeys.Log_PlanSkip,
            SkipReason.Kept => throw new ArgumentOutOfRangeException(nameof(step), skip.Reason, "Kept is not a plan skip."),
        }, [skip.Path]),
        IgnoreStep ignore => (ignore.Reason switch
        {
            IgnoreReason.NotDos83 => UiKeys.Log_PlanIgnoreName,
            IgnoreReason.PathTooLong => UiKeys.Log_PlanIgnoreLong,
            IgnoreReason.TypeMismatch => UiKeys.Log_PlanIgnoreType,
            IgnoreReason.NotValidOnPc => UiKeys.Log_PlanIgnorePcName,
            IgnoreReason.CaseCollision => UiKeys.Log_PlanIgnoreCaseClash,
        }, [ignore.Path]),
        _ => throw new ArgumentOutOfRangeException(nameof(step)),
    };
}
