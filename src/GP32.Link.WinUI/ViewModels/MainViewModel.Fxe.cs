using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GP32.Link.Core.Fxe;
using GP32.Link.WinUI.Services;
using GP32.Link.WinUI.Views;

namespace GP32.Link.WinUI.ViewModels;

public enum FilePane { Pc, Gp32 }

// .fxe support: icons in the file lists, the Details dialog and its log lines.
public partial class MainViewModel
{
    private CancellationTokenSource? _pcIconLoad;
    private FxeHeaderCache? _gp32HeaderCache;
    private bool _fxeDetailsBusy;

    private sealed record FxeLoad(FxeInspection? Inspection, FxeException? Error);

    /// <summary>The list the user touched last: the Details button and Alt+Enter act on its selection.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ShowDetailsCommand))]
    private FilePane _activePane = FilePane.Pc;

    partial void OnSelectedPcFileChanged(FileDisplayItem? value) => NotifyDetailsCommands();

    partial void OnSelectedGp32FileChanged(FileDisplayItem? value) => NotifyDetailsCommands();

    private static string AppDataRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GP32.Link.WinUI");

    internal string FxeBackupDirectory => Path.Combine(AppDataRoot, "backups", "fxe");

    private FxeHeaderCache Gp32HeaderCache =>
        _gp32HeaderCache ??= new FxeHeaderCache(Path.Combine(AppDataRoot, "cache", "fxe-headers"));

    internal void LogFxe(string key, params object?[] args) => AppendUiLog(LocalizedStrings.Fmt(key, args));

    internal static string FormatFileDate(DateTime time) => time.ToString("dd/MM/yyyy HH:mm");

    // ── Details commands ─────────────────────────────────────

    private bool CanShowDetails() => CanShowDetailsFor(ActivePane);

    private bool CanShowPcDetails() => CanShowDetailsFor(FilePane.Pc);

    private bool CanShowGp32Details() => CanShowDetailsFor(FilePane.Gp32);

    private bool CanShowDetailsFor(FilePane pane) =>
        !_fxeDetailsBusy && (pane == FilePane.Gp32 ? SelectedGp32File : SelectedPcFile)?.IsFxe == true;

    private void NotifyDetailsCommands()
    {
        ShowDetailsCommand.NotifyCanExecuteChanged();
        ShowPcDetailsCommand.NotifyCanExecuteChanged();
        ShowGp32DetailsCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanShowDetails))]
    private Task ShowDetails() => ShowDetailsForAsync(ActivePane);

    [RelayCommand(CanExecute = nameof(CanShowPcDetails))]
    private Task ShowPcDetails() => ShowDetailsForAsync(FilePane.Pc);

    [RelayCommand(CanExecute = nameof(CanShowGp32Details))]
    private Task ShowGp32Details() => ShowDetailsForAsync(FilePane.Gp32);

    // One dialog at a time: WinUI throws when a second ContentDialog opens, and every entry point funnels through here.
    private async Task ShowDetailsForAsync(FilePane pane)
    {
        var item = pane == FilePane.Gp32 ? SelectedGp32File : SelectedPcFile;
        if (_fxeDetailsBusy || item is not { IsFxe: true })
            return;

        _fxeDetailsBusy = true;
        NotifyDetailsCommands();
        try
        {
            if (pane == FilePane.Gp32)
            {
                var load = await FetchGp32LoadAsync(item);
                if (load is not null)
                    await ShowDetailsDialogAsync(item, FxeDetailsSource.Gp32, load, modified: null);
            }
            else
            {
                var load = await InspectAsync(item.FullPath);
                var modified = load.Error is null ? File.GetLastWriteTime(item.FullPath) : (DateTime?)null;
                await ShowDetailsDialogAsync(item, FxeDetailsSource.Pc, load, modified);
            }
        }
        finally
        {
            _fxeDetailsBusy = false;
            NotifyDetailsCommands();
        }
    }

    private static async Task<FxeLoad> InspectAsync(string path)
    {
        try
        {
            return new FxeLoad(await Task.Run(() => FxeReader.Inspect(path)), null);
        }
        catch (FxeException ex)
        {
            return new FxeLoad(null, ex);
        }
    }

    // The listing carries no header, so the file is fetched into a temporary copy (a plain read: nothing is written to the SMC).
    // Returns null when the transfer itself failed; the status bar already says why.
    private async Task<FxeLoad?> FetchGp32LoadAsync(FileDisplayItem item)
    {
        var tempDirectory = Path.Combine(AppDataRoot, "cache", "fxe-tmp");
        var tempFile = Path.Combine(tempDirectory, $"{Guid.NewGuid():N}.fxe");
        LogFxe("Log_FxeGp32Fetch", item.Name);
        ProgressValue = 0;

        try
        {
            Directory.CreateDirectory(tempDirectory);
            var download = await ExecuteUsbOperationAsync(
                command: "get",
                path: item.FullPath,
                startMessage: LocalizedStrings.Fmt("Msg_FxeGp32Start", item.Name),
                work: async protocol =>
                {
                    long transferred = 0;
                    await using var fs = File.Create(tempFile);
                    await protocol.GetFileAsync(item.FullPath, fs, new Progress<long>(b =>
                    {
                        transferred = b;
                        ProgressValue = item.SizeBytes > 0 ? b * 100.0 / item.SizeBytes : 0;
                    }));
                    return new UsbOperationResult<bool>(true, transferred);
                });

            if (!download.Success)
                return null;

            var load = await InspectAsync(tempFile);
            if (load.Inspection is { } inspection)
            {
                Gp32HeaderCache.Store(item.FullPath, item.SizeBytes, inspection.Header.Raw);
                ApplyGp32Icon(item);
            }

            return load;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusMessage = LocalizedStrings.Fmt("Msg_Error", ex.Message);
            LogFxe("Log_FxeOpenFailed", item.Name, ex.Message);
            return null;
        }
        finally
        {
            TryDelete(tempFile);
        }
    }

    private async Task ShowDetailsDialogAsync(FileDisplayItem item, FxeDetailsSource source, FxeLoad load, DateTime? modified)
    {
        var details = new FxeDetailsViewModel(this, source, item.Name, item.FullPath, load.Inspection, load.Error, modified);
        if (load.Error is not null)
        {
            LogFxe("Log_FxeOpenFailed", item.Name, FxeMessages.Describe(load.Error));
        }
        else
        {
            details.LogOpened();
            if (load.Inspection is { IsConsistent: false } inconsistent)
                LogFxe("Log_FxeOpenWarning", item.Name, FxeMessages.Describe(inconsistent.Problem));
        }

        await new FxeDetailsDialog(details, App.MainWindowRef!.Content.XamlRoot).ShowAsync();
        LogFxe(details.IsDirty ? "Log_FxeClosedDirty" : "Log_FxeClosed", item.Name);
    }

    // ── Hooks used by the dialog ─────────────────────────────

    /// <summary>One summary line in transfers.log, in the same format as the USB commands.</summary>
    internal async Task RecordFxeEditAsync(string path, long bytesWritten, string outcome, TimeSpan duration)
    {
        var line = $"{DateTimeOffset.Now:O} | command=fxe-edit | path={path} | bytes={bytesWritten} | outcome={outcome} | duration_ms={duration.TotalMilliseconds:F0}";
        try
        {
            await File.AppendAllTextAsync(_transferLogPath, line + Environment.NewLine);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogFxe("Log_FxeLogFileError", ex.Message);
        }
    }

    /// <summary>Called once the header on disk has been rewritten: refresh the row's icon and date.</summary>
    internal void OnFxeSaved(string path)
    {
        StatusMessage = LocalizedStrings.Fmt("Msg_FxeSaved", Path.GetFileName(path));
        var item = PcFiles.FirstOrDefault(f => string.Equals(f.FullPath, path, StringComparison.OrdinalIgnoreCase));
        if (item is null)
            return;

        item.DateText = FormatFileDate(File.GetLastWriteTime(path));
        _ = LoadPcFxeIconsAsync((FileDisplayItem[])[item], CancellationToken.None);
    }

    // ── Icons in the PC list ─────────────────────────────────

    private void StartPcFxeIconLoad()
    {
        _pcIconLoad?.Cancel();
        var targets = PcFiles.Where(f => f.IsFxe).ToList();
        if (targets.Count == 0)
        {
            _pcIconLoad = null;
            return;
        }

        var cts = new CancellationTokenSource();
        _pcIconLoad = cts;
        _ = LoadPcFxeIconsAsync(targets, cts.Token);
    }

    // Headers are read on the thread pool and the bitmap is built back on the UI thread.
    // A load made stale by a newer refresh is dropped.
    private static async Task LoadPcFxeIconsAsync(IReadOnlyList<FileDisplayItem> items, CancellationToken ct)
    {
        foreach (var item in items)
        {
            if (ct.IsCancellationRequested)
                return;

            var path = item.FullPath;
            var bgra = await Task.Run(() => ReadPcIcon(path));
            if (bgra is not null && !ct.IsCancellationRequested)
                item.IconSource = FxeIconRenderer.ToBitmap(bgra, FxeIconRenderer.ListSide);
        }
    }

    private static byte[]? ReadPcIcon(string path)
    {
        try
        {
            return FxeIconRenderer.ToListBgra(FxeReader.ReadHeader(path).Icon);
        }
        catch (FxeException)
        {
            return null; // not a readable .fxe: the row keeps the shell icon
        }
    }

    // ── Icons in the GP32 list (from headers already seen) ───

    private void ApplyCachedGp32Icons()
    {
        foreach (var item in Gp32Files.Where(f => f.IsFxe))
            ApplyGp32Icon(item);
    }

    private void ApplyGp32Icon(FileDisplayItem item)
    {
        if (Gp32HeaderCache.TryGet(item.FullPath, item.SizeBytes, out var header))
            item.IconSource = FxeIconRenderer.ToBitmap(FxeIconRenderer.ToListBgra(header.Icon), FxeIconRenderer.ListSide);
    }

    /// <summary>Remembers the header of a .fxe just copied to or from the GP32 so its icon shows in the GP32 list.</summary>
    private void RememberGp32Header(string localPath, string gp32Path, long size)
    {
        if (!localPath.EndsWith(".fxe", StringComparison.OrdinalIgnoreCase))
            return;

        try
        {
            Gp32HeaderCache.Store(gp32Path, size, FxeReader.ReadHeader(localPath).Raw);
        }
        catch (FxeException)
        {
            // Not a valid .fxe: nothing to remember.
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A leftover temporary file is harmless.
        }
    }
}
