using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GP32.Link.Core;
using GP32.Link.Core.Fxe;
using GP32.Link.Core.Logging;
using GP32.Link.Core.Protocol;
using GP32.Link.WinUI.Services;
using GP32.Link.WinUI.Views;
using GP32.Link.Core.Localization;

namespace GP32.Link.WinUI.ViewModels;

public enum FilePane { Pc, Gp32 }

// .fxe support: icons in the file lists, the Details dialog and its log lines.
public partial class MainViewModel
{
    private const int PruneEveryStores = 200; // Keeps growth to about 200 entries beyond the 2,000-entry cap between prunes.

    private CancellationTokenSource? _pcIconLoad;
    private volatile FxeHeaderCache? _gp32HeaderCache;
    private static int _gp32HeaderCachePruneStarted;
    private static readonly object _gp32HeaderCachePruneLock = new();
    private readonly object _gp32HeaderCacheStoreSync = new();
    private long _gp32HeaderCacheStoresSincePrune;
    private bool _fxeDetailsBusy;

    private sealed record FxeLoad(FxeInspection? Inspection, FxeException? Error);

    /// <summary>The list the user touched last: the Details button and Alt+Enter act on its selection.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ShowDetailsCommand))]
    private FilePane _activePane = FilePane.Pc;

    partial void OnSelectedPcFileChanged(FileDisplayItem? value) => NotifyDetailsCommands();

    partial void OnSelectedGp32FileChanged(FileDisplayItem? value) => NotifyDetailsCommands();

    internal string FxeBackupDirectory => AppPaths.Default.FxeBackups;

    private void SetGp32Card(uint capacity, string? smcId)
    {
        var cache = new FxeHeaderCache(
            AppPaths.Default.FxeHeaderCache,
            FxeHeaderCache.CardKey(smcId, capacity));
        lock (_gp32HeaderCacheStoreSync)
        {
            _gp32HeaderCache = cache;
            Interlocked.Exchange(ref _gp32HeaderCacheStoresSincePrune, 0);
        }

        if (Interlocked.Exchange(ref _gp32HeaderCachePruneStarted, 1) == 0)
            StartGp32HeaderCachePrune(cache);
    }

    private void ClearGp32Card()
    {
        lock (_gp32HeaderCacheStoreSync)
        {
            _gp32HeaderCache = null;
            Interlocked.Exchange(ref _gp32HeaderCacheStoresSincePrune, 0);
        }
    }

    private static void StartGp32HeaderCachePrune(FxeHeaderCache cache)
    {
        _ = Task.Run(() =>
        {
            lock (_gp32HeaderCachePruneLock)
            {
                try
                {
                    cache.Prune();
                }
                catch (Exception)
                {
                    // Pruning is cosmetic and has no suitable localized log key.
                }
            }
        });
    }

    private void StoreGp32Header(FxeHeaderCache cache, string gp32Path, long size, ReadOnlySpan<byte> header)
    {
        if (!cache.Store(gp32Path, size, header))
            return;

        long stores;
        lock (_gp32HeaderCacheStoreSync)
        {
            if (!ReferenceEquals(cache, _gp32HeaderCache))
                return;

            stores = Interlocked.Increment(ref _gp32HeaderCacheStoresSincePrune);
        }

        if (stores % PruneEveryStores == 0)
            StartGp32HeaderCachePrune(cache);
    }

    private async Task<string?> ReadSmcIdAsync(Gp32Protocol protocol)
    {
        try
        {
            return await Task.Run(protocol.GetSmcId);
        }
        catch (Exception ex) when (!protocol.RequiresReconnect(ex))
        {
            return null;
        }
    }


    internal static string FormatFileDate(DateTime time) => UiFormat.FileDate(time, LocalizedStrings.Instance.Culture);

    // ── Details commands ─────────────────────────────────────

    private bool CanShowDetails() => CanShowDetailsFor(ActivePane);

    private bool CanShowPcDetails() => CanShowDetailsFor(FilePane.Pc);

    private bool CanShowGp32Details() => CanShowDetailsFor(FilePane.Gp32);

    private bool CanShowDetailsFor(FilePane pane) =>
        !_fxeDetailsBusy && !IsBatchRunning && (pane == FilePane.Gp32 ? SelectedGp32File : SelectedPcFile)?.IsFxe == true;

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
        if (item.SizeBytes > FxeLayout.MaxFileSize)
        {
            StatusMessage = LocalizedStrings.Fmt(UiKeys.Msg_FxeTooLarge, item.Name);
            LogLocalized(UiKeys.Log_FxeOpenFailed, item.Name, StatusMessage);
            return null;
        }

        var tempDirectory = AppPaths.Default.FxeTemp;
        var tempFile = Path.Combine(tempDirectory, $"{Guid.NewGuid():N}.fxe");
        LogLocalized(UiKeys.Log_FxeGp32Fetch, item.Name);
        ProgressValue = 0;
        var progressTicket = _progress.Begin();

        try
        {
            Directory.CreateDirectory(tempDirectory);
            var download = await ExecuteUsbOperationAsync(
                command: LogCommand.Get,
                path: item.FullPath,
                startMessage: LocalizedStrings.Fmt(UiKeys.Msg_FxeGp32Start, item.Name),
                work: async protocol =>
                {
                    long transferred = 0;
                    var progress = new Progress<long>(b =>
                    {
                        if (_progress.IsCurrent(progressTicket))
                        {
                            transferred = b;
                            ProgressValue = item.SizeBytes > 0 ? b * 100.0 / item.SizeBytes : 0;
                        }
                    });
                    await using var fs = File.Create(tempFile);
                    await Task.Run(() => protocol.GetFileAsync(
                        item.FullPath, fs, progress, maxSize: FxeLayout.MaxFileSize));
                    return new UsbOperationResult<bool>(true, transferred);
                });

            if (!download.Success)
                return null;

            _progress.Invalidate();

            var load = await InspectAsync(tempFile);
            if (load.Inspection is { } inspection)
            {
                if (_gp32HeaderCache is { } cache)
                    StoreGp32Header(cache, item.FullPath, item.SizeBytes, inspection.Header.Raw);
                ApplyGp32Icon(item);
            }

            return load;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _progress.Invalidate();
            StatusMessage = ErrorText.Status(ex);
            LogLocalized(UiKeys.Log_FxeOpenFailed, item.Name, StatusMessage);
            return null;
        }
        finally
        {
            _progress.Invalidate();
            TryDelete(tempFile);
        }
    }

    private async Task ShowDetailsDialogAsync(FileDisplayItem item, FxeDetailsSource source, FxeLoad load, DateTime? modified)
    {
        var details = new FxeDetailsViewModel(this, source, item.Name, item.FullPath, load.Inspection, load.Error, modified);
        if (load.Error is not null)
        {
            LogLocalized(UiKeys.Log_FxeOpenFailed, item.Name, FxeMessages.Describe(load.Error));
        }
        else
        {
            details.LogOpened();
            if (load.Inspection is { IsConsistent: false } inconsistent)
                LogLocalized(UiKeys.Log_FxeOpenWarning, item.Name, FxeMessages.Describe(inconsistent.Problem));
        }

        await TransferDialogs.ShowAsync(new FxeDetailsDialog(details, App.MainWindowRef!.Content.XamlRoot));
        LogLocalized(details.IsDirty ? UiKeys.Log_FxeClosedDirty : UiKeys.Log_FxeClosed, item.Name);
    }

    // ── Hooks used by the dialog ─────────────────────────────

    /// <summary>Called once the header on disk has been rewritten: refresh the row's icon and date.</summary>
    internal void OnFxeSaved(string path)
    {
        StatusMessage = LocalizedStrings.Fmt(UiKeys.Msg_FxeSaved, Path.GetFileName(path));
        var item = PcFiles.FirstOrDefault(f => string.Equals(f.FullPath, path, StringComparison.OrdinalIgnoreCase));
        if (item is null)
            return;

        item.DateText = FormatFileDate(File.GetLastWriteTime(path));
        StartPcFxeIconLoad(); // supersedes a load that may still hold the old header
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
        if (_gp32HeaderCache is { } cache && cache.TryGet(item.FullPath, item.SizeBytes, out var header))
            item.IconSource = FxeIconRenderer.ToBitmap(FxeIconRenderer.ToListBgra(header.Icon), FxeIconRenderer.ListSide);
    }

    /// <summary>Remembers the header of a .fxe just copied to or from the GP32 so its icon shows in the GP32 list.</summary>
    private void RememberGp32Header(string gp32Path, byte[] data)
    {
        if (!gp32Path.EndsWith(".fxe", StringComparison.OrdinalIgnoreCase) || data.Length < FxeLayout.HeaderSize)
            return;

        if (_gp32HeaderCache is { } cache)
            StoreGp32Header(cache, gp32Path, data.Length, data.AsSpan(0, FxeLayout.HeaderSize));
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
