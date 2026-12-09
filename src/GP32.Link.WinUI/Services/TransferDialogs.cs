using System.Runtime.InteropServices;
using GP32.Link.Core.Sync;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using GP32.Link.Core.Localization;

namespace GP32.Link.WinUI.Services;

/// <param name="Preview">Write the plan to the Log and stop: nothing is copied or deleted.</param>
internal sealed record SyncDialogChoice(SyncMode Mode, bool SkipSameSize, bool Preview);

/// <summary>The dialogs of copying and synchronising, built in code like the other dialogs of the app.</summary>
internal static class TransferDialogs
{
    private const double BodyWidth = 460;
    // Keep retries bounded when another ContentDialog is open; each retry waits 250 ms.
    private const int MaxShowAttempts = 120;
    private const int ShowRetryDelay = 250;
    internal const string MonoFontFamily = "Cascadia Mono, Consolas";

    private static LocalizedStrings Loc => LocalizedStrings.Instance;

    private static XamlRoot Root => App.MainWindowRef!.Content.XamlRoot;

    /// <summary>
    /// WinUI refuses a second ContentDialog while one is open (the Options dialog, for instance). A job that has to
    /// ask something waits for its turn, up to 30 seconds, instead of failing.
    /// </summary>
    public static async Task<ContentDialogResult> ShowAsync(ContentDialog dialog)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await dialog.ShowAsync();
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException && attempt < MaxShowAttempts)
            {
                await Task.Delay(ShowRetryDelay);
            }
        }
    }

    public static Task ShowMessageAsync(string title, string body) =>
        ShowAsync(new ContentDialog
        {
            Title = UiMessageSanitizer.SanitizeText(title),
            Content = Text(UiMessageSanitizer.SanitizeText(body)),
            CloseButtonText = Loc[UiKeys.Dlg_Ok],
            XamlRoot = Root,
        });

    /// <summary>Explains how to synchronise and shows which of the conditions are met.</summary>
    public static Task ShowSyncInstructionsAsync(bool connected, SyncFolderResult folder)
    {
        var panel = new StackPanel { Spacing = 12, Width = BodyWidth };
        panel.Children.Add(Text(Loc[UiKeys.Sync_InstrIntro]));
        panel.Children.Add(Text(LocalizedStrings.Fmt(
            UiKeys.Sync_InstrSteps, string.Join(", ", SyncFolderCheck.RequiredFolders))));
        panel.Children.Add(new TextBlock { Text = Loc[UiKeys.Sync_InstrStatus], FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        panel.Children.Add(Text(State(connected, Loc[connected ? UiKeys.Sync_StateConnected : UiKeys.Sync_StateNotConnected])));
        panel.Children.Add(Text(State(folder.IsValid, FolderState(folder))));

        return ShowAsync(new ContentDialog
        {
            Title = Loc[UiKeys.Sync_InstrTitle],
            Content = panel,
            CloseButtonText = Loc[UiKeys.Fxe_Close],
            XamlRoot = Root,
        });
    }

    public static async Task<SyncDialogChoice?> ShowSyncOptionsAsync(string folder)
    {
        var modes = new RadioButtons { SelectedIndex = 0, MaxWidth = BodyWidth };
        modes.Items.Add(Loc[UiKeys.Sync_ModeUnion]);
        modes.Items.Add(Loc[UiKeys.Sync_ModeMirrorToPc]);
        modes.Items.Add(Loc[UiKeys.Sync_ModeMirrorToSmc]);
        var skipSame = new CheckBox { Content = Loc[UiKeys.Sync_OptSkipSame] };
        var preview = new CheckBox { Content = Loc[UiKeys.Sync_OptPreview], MaxWidth = BodyWidth };

        var panel = new StackPanel { Spacing = 12, Width = BodyWidth };
        panel.Children.Add(new TextBlock
        {
            Text = LocalizedStrings.Fmt(UiKeys.Sync_OptTarget, UiMessageSanitizer.SanitizeText(folder)),
            TextTrimming = TextTrimming.CharacterEllipsis,
            FontFamily = new Microsoft.UI.Xaml.Media.FontFamily(MonoFontFamily),
            FontSize = 12,
        });
        panel.Children.Add(modes);
        panel.Children.Add(skipSame);
        panel.Children.Add(preview);

        var dialog = new ContentDialog
        {
            Title = Loc[UiKeys.Sync_OptTitle],
            Content = panel,
            PrimaryButtonText = Loc[UiKeys.Sync_Start],
            CloseButtonText = Loc[UiKeys.Dlg_Cancel],
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = Root,
        };
        if (await ShowAsync(dialog) != ContentDialogResult.Primary)
            return null;

        var mode = modes.SelectedIndex switch
        {
            1 => SyncMode.MirrorToPc,
            2 => SyncMode.MirrorToSmc,
            _ => SyncMode.Union,
        };
        return new SyncDialogChoice(mode, skipSame.IsChecked == true, preview.IsChecked == true);
    }

    /// <summary>A mirror deletes: the user sees how much and from where before anything goes.</summary>
    public static async Task<bool> ConfirmMirrorAsync(SyncMode mode, SyncPlan plan, IReadOnlyList<string> samples)
    {
        var panel = new StackPanel { Spacing = 12, Width = BodyWidth };
        panel.Children.Add(Text(LocalizedStrings.Fmt(
            mode == SyncMode.MirrorToSmc ? UiKeys.Sync_ConfirmBodySmc : UiKeys.Sync_ConfirmBodyPc,
            plan.FilesToDelete, plan.DirectoriesToDelete)));
        if (samples.Count > 0)
        {
            var list = string.Join('\n', samples.Select(UiMessageSanitizer.SanitizeText));
            var more = plan.FilesToDelete + plan.DirectoriesToDelete - samples.Count;
            if (more > 0)
                list += "\n" + LocalizedStrings.Fmt(UiKeys.Sync_ConfirmMore, more);
            panel.Children.Add(new TextBlock
            {
                Text = list,
                FontFamily = new Microsoft.UI.Xaml.Media.FontFamily(MonoFontFamily),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true,
            });
        }

        var dialog = new ContentDialog
        {
            Title = Loc[UiKeys.Sync_ConfirmTitle],
            Content = panel,
            PrimaryButtonText = Loc[UiKeys.Sync_ConfirmButton],
            CloseButtonText = Loc[UiKeys.Dlg_Cancel],
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = Root,
        };
        return await ShowAsync(dialog) == ContentDialogResult.Primary;
    }

    /// <summary>The file exists on both sides: overwrite or skip (a copy), or pick the version to keep (a union).</summary>
    public static async Task<ConflictAnswer> AskConflictAsync(ConflictInfo info)
    {
        var step = info.Step;
        var union = step.Direction is null;
        var panel = new StackPanel { Spacing = 12, Width = BodyWidth };
        panel.Children.Add(Text(LocalizedStrings.Fmt(
            union ? UiKeys.Sync_ConflictBody : UiKeys.Xfer_OverwriteBody,
            UiMessageSanitizer.SanitizeText(step.Path), Describe(step.PcSize, step.PcModified),
            Describe(step.SmcSize, null))));

        CheckBox? applyToRest = null;
        if (info.Remaining > 0)
        {
            applyToRest = new CheckBox { Content = Loc[UiKeys.Xfer_ApplyToRest] };
            panel.Children.Add(applyToRest);
        }

        var dialog = new ContentDialog
        {
            Title = Loc[union ? UiKeys.Sync_ConflictTitle : UiKeys.Dlg_OverwriteTitle],
            Content = panel,
            PrimaryButtonText = Loc[union ? UiKeys.Sync_KeepPc : UiKeys.Dlg_Overwrite],
            SecondaryButtonText = Loc[union ? UiKeys.Sync_KeepSmc : UiKeys.Xfer_Skip],
            CloseButtonText = Loc[union ? UiKeys.Xfer_Skip : UiKeys.Dlg_Cancel],
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = Root,
        };

        var result = await ShowAsync(dialog);
        var choice = (result, union) switch
        {
            (ContentDialogResult.Primary, true) => ConflictChoice.UsePc,
            (ContentDialogResult.Secondary, true) => ConflictChoice.UseSmc,
            (ContentDialogResult.Primary, false) => step.Direction == SyncDirection.PcToSmc ? ConflictChoice.UsePc : ConflictChoice.UseSmc,
            (ContentDialogResult.Secondary, false) => ConflictChoice.Skip,
            (_, true) => ConflictChoice.Skip,
            _ => ConflictChoice.Cancel,
        };
        return new ConflictAnswer(choice, applyToRest?.IsChecked == true);
    }

    private static string Describe(long size, DateTime? modified) =>
        modified is { } time
            ? $"{UiFormat.Size(size, Loc.Culture)}, {UiFormat.FileDate(time, Loc.Culture)}"
            : UiFormat.Size(size, Loc.Culture);

    private static string State(bool ok, string text) => $"{(ok ? "✓" : "✗")}  {text}";

    internal static string FolderState(SyncFolderResult folder) => folder.Status switch
    {
        SyncFolderStatus.Valid when folder.IsEmpty => Loc[UiKeys.Sync_StateFolderEmpty],
        SyncFolderStatus.Valid => Loc[UiKeys.Sync_StateFolderOk],
        SyncFolderStatus.MissingFolders => LocalizedStrings.Fmt(UiKeys.Sync_StateFolderMissing, string.Join(", ", folder.Missing)),
        SyncFolderStatus.Unreadable => Loc[UiKeys.Sync_StateFolderUnreadable],
        _ => Loc[UiKeys.Sync_StateFolderNotFound],
    };

    private static TextBlock Text(string text) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        IsTextSelectionEnabled = true,
    };
}

/// <summary>Asks the user through the dialogs above. Runs on the UI thread: the runner is awaited from there.</summary>
internal sealed class DialogConflictResolver : IConflictResolver
{
    public Task<ConflictAnswer> ResolveAsync(ConflictInfo conflict, CancellationToken ct) =>
        TransferDialogs.AskConflictAsync(conflict);
}
