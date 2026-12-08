using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GP32.Link.Core.Protocol;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage;
using Windows.Storage.FileProperties;

namespace GP32.Link.WinUI.ViewModels;

public enum FileSortColumn
{
    Name,
    Type,
    Size,
    Date,
}

public partial class FileDisplayItem : ObservableObject
{
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _type = "";
    [ObservableProperty] private string _sizeText = "";
    [ObservableProperty] private bool _isDirectory;
    [ObservableProperty] private string _fullPath = "";
    [ObservableProperty] private string _dateText = "";
    [ObservableProperty] private ImageSource? _iconSource;
    [ObservableProperty] private long _sizeBytes;
    [ObservableProperty] private bool _isParentEntry;
    [ObservableProperty] private DateTime _date;

    public bool IsFxe => !IsDirectory && Name.EndsWith(".fxe", StringComparison.OrdinalIgnoreCase);

    // AutomationPeers announce ListView rows through this: only the parts that exist
    // (a GP32 entry has no date, and a folder has no size).
    public override string ToString() =>
        string.Join("    ", new[] { Name, SizeText, DateText }.Where(p => !string.IsNullOrWhiteSpace(p)));
}

public partial class MainViewModel : ObservableObject
{
    private const string PcDrivesLevelPath = "::drives::";
    private const int MaxUiLogLines = 600;

    private readonly UsbTransport _usb = new();
    private readonly SemaphoreSlim _usbQueue = new(1, 1);
    private readonly Queue<string> _uiLogLines = new();
    private readonly string _transferLogPath;
    private readonly string _transferDebugLogPath;
    private Gp32Protocol? _protocol;
    private bool _reconnectRequired;

    [ObservableProperty] private string _statusMessage = Services.LocalizedStrings.Instance["Msg_OfflineReady"];
    [ObservableProperty] private double _progressValue;
    [ObservableProperty] private string _pcCurrentPath = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    [ObservableProperty] private string _gp32CurrentPath = @"gp:\";
    [ObservableProperty] private ObservableCollection<FileDisplayItem> _pcFiles = new();
    [ObservableProperty] private ObservableCollection<FileDisplayItem> _gp32Files = new();
    [ObservableProperty] private FileDisplayItem? _selectedPcFile;
    [ObservableProperty] private FileDisplayItem? _selectedGp32File;
    [ObservableProperty] private bool _isConnected;
    [ObservableProperty] private bool _isOfflineMode = true;
    [ObservableProperty] private string _smcInfoText = Services.LocalizedStrings.Instance["Msg_SmcNotConnected"];
    [ObservableProperty] private int _selectedPcCount;
    [ObservableProperty] private int _selectedGp32Count;
    [ObservableProperty] private bool _usbDebugLoggingEnabled;
    [ObservableProperty] private string _logText = "";

    [ObservableProperty] private FileSortColumn _pcSortColumn = FileSortColumn.Name;
    [ObservableProperty] private bool _pcSortAscending = true;
    [ObservableProperty] private FileSortColumn _gpSortColumn = FileSortColumn.Name;
    [ObservableProperty] private bool _gpSortAscending = true;

    partial void OnIsOfflineModeChanged(bool value) =>
        OnPropertyChanged(nameof(OfflineBadgeVisibility));

    public Visibility OfflineBadgeVisibility =>
        IsOfflineMode ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Localized strings for XAML bindings: {Binding L[Key]}.</summary>
    public Services.LocalizedStrings L => Services.LocalizedStrings.Instance;

    /// <summary>Formatted selection counter for the status bar (localized).</summary>
    public string StatusSelection =>
        string.Format(Services.LocalizedStrings.Instance["Status_PcSel"], SelectedPcCount, SelectedGp32Count);

    partial void OnSelectedPcCountChanged(int value) => OnPropertyChanged(nameof(StatusSelection));
    partial void OnSelectedGp32CountChanged(int value) => OnPropertyChanged(nameof(StatusSelection));

    partial void OnPcSortColumnChanged(FileSortColumn value) => NotifyPcSortStates();
    partial void OnPcSortAscendingChanged(bool value) => NotifyPcSortStates();
    partial void OnGpSortColumnChanged(FileSortColumn value) => NotifyGpSortStates();
    partial void OnGpSortAscendingChanged(bool value) => NotifyGpSortStates();

    private void NotifyPcSortStates()
    {
        OnPropertyChanged(nameof(PcNameSortState));
        OnPropertyChanged(nameof(PcTypeSortState));
        OnPropertyChanged(nameof(PcSizeSortState));
        OnPropertyChanged(nameof(PcDateSortState));
    }

    private void NotifyGpSortStates()
    {
        OnPropertyChanged(nameof(GpNameSortState));
        OnPropertyChanged(nameof(GpTypeSortState));
        OnPropertyChanged(nameof(GpSizeSortState));
    }

    public Views.ColumnSortState PcNameSortState => SortStateFor(FileSortColumn.Name, PcSortColumn, PcSortAscending);
    public Views.ColumnSortState PcTypeSortState => SortStateFor(FileSortColumn.Type, PcSortColumn, PcSortAscending);
    public Views.ColumnSortState PcSizeSortState => SortStateFor(FileSortColumn.Size, PcSortColumn, PcSortAscending);
    public Views.ColumnSortState PcDateSortState => SortStateFor(FileSortColumn.Date, PcSortColumn, PcSortAscending);
    // The GP32 panel has no Date column: the link protocol's ls carries no timestamps,
    // so a date there would be invented data.
    public Views.ColumnSortState GpNameSortState => SortStateFor(FileSortColumn.Name, GpSortColumn, GpSortAscending);
    public Views.ColumnSortState GpTypeSortState => SortStateFor(FileSortColumn.Type, GpSortColumn, GpSortAscending);
    public Views.ColumnSortState GpSizeSortState => SortStateFor(FileSortColumn.Size, GpSortColumn, GpSortAscending);

    private static Views.ColumnSortState SortStateFor(FileSortColumn column, FileSortColumn active, bool ascending) =>
        column == active
            ? ascending ? Views.ColumnSortState.Ascending : Views.ColumnSortState.Descending
            : Views.ColumnSortState.None;

    /// <summary>
    /// Click on a column header, Explorer-style: clicking the active column inverts the
    /// direction, a new column starts with Explorer's default direction (Name/Type up,
    /// Size/Date down). "Always keep this folder first" stays: ".." is pinned and
    /// folders come before files in both directions.
    /// </summary>
    [RelayCommand]
    private void SortPc(string column)
    {
        var parsed = Enum.TryParse<FileSortColumn>(column, out var c) ? c : FileSortColumn.Name;
        if (parsed == PcSortColumn)
            PcSortAscending = !PcSortAscending;
        else
        {
            PcSortColumn = parsed;
            PcSortAscending = parsed is FileSortColumn.Name or FileSortColumn.Type;
        }
        ApplyPcSort();
    }

    [RelayCommand]
    private void SortGp(string column)
    {
        var parsed = Enum.TryParse<FileSortColumn>(column, out var c) ? c : FileSortColumn.Name;
        if (parsed == GpSortColumn)
            GpSortAscending = !GpSortAscending;
        else
        {
            GpSortColumn = parsed;
            GpSortAscending = parsed is FileSortColumn.Name or FileSortColumn.Type;
        }
        ApplyGpSort();
    }

    private void ApplyPcSort() =>
        SortInPlace(PcFiles, (a, b) => CompareItems(a, b, PcSortColumn, PcSortAscending));

    private void ApplyGpSort() =>
        SortInPlace(Gp32Files, (a, b) => CompareItems(a, b, GpSortColumn, GpSortAscending));

    private static int CompareItems(FileDisplayItem a, FileDisplayItem b, FileSortColumn column, bool ascending)
    {
        // Pinned ".." first, then folders before files, like Explorer's details view.
        if (a.IsParentEntry != b.IsParentEntry)
            return a.IsParentEntry ? -1 : 1;
        if (a.IsDirectory != b.IsDirectory)
            return a.IsDirectory ? -1 : 1;

        var result = column switch
        {
            FileSortColumn.Type => CompareText(a.Type, b.Type),
            FileSortColumn.Size => a.SizeBytes.CompareTo(b.SizeBytes),
            FileSortColumn.Date => a.Date.CompareTo(b.Date),
            _ => CompareText(a.Name, b.Name),
        };
        if (result == 0 && column != FileSortColumn.Name)
            result = CompareText(a.Name, b.Name);

        return ascending ? result : -result;
    }

    private static int CompareText(string x, string y) =>
        string.Compare(x, y, StringComparison.CurrentCultureIgnoreCase);

    /// <summary>
    /// Reorders the collection with Move so the ListView containers (and the selection
    /// they hold) survive sorting; no Reset, nothing is recreated.
    /// </summary>
    private static void SortInPlace(ObservableCollection<FileDisplayItem> items, Comparison<FileDisplayItem> compare)
    {
        if (items.Count < 2)
            return;

        var sorted = items.ToList();
        sorted.Sort(compare);

        // item -> current index (reference equality: entries are unique per listing)
        var positions = new Dictionary<FileDisplayItem, int>(items.Count);
        for (var i = 0; i < items.Count; i++)
            positions[items[i]] = i;

        for (var i = 0; i < sorted.Count; i++)
        {
            var from = positions[sorted[i]];
            if (from == i)
                continue;

            items.Move(from, i);
            positions[sorted[i]] = i;
            // Move(from, i) shifted the block i..from-1 up by one: refresh their positions.
            for (var k = i + 1; k <= from; k++)
                positions[items[k]] = k;
        }
    }

    public Visibility UsbDebugMenuVisibility =>
#if DEBUG
        Visibility.Visible;
#else
        Visibility.Collapsed;
#endif

    public MainViewModel()
    {
        Services.LocalizedStrings.Instance.PropertyChanged += (_, _) => OnLanguageChanged();
        var appDataRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GP32.Link.WinUI");
        var logsRoot = Path.Combine(appDataRoot, "logs");
        Directory.CreateDirectory(logsRoot);
        _transferLogPath = Path.Combine(logsRoot, "transfers.log");
        _transferDebugLogPath = Path.Combine(logsRoot, "transfers-debug.log");
        LoadLogPreview();
        AppendUiLog(Services.LocalizedStrings.Fmt("Msg_LogInit", _transferLogPath));

        _ = RefreshPcFilesAsync();
        LoadMockGp32();
    }

    private sealed record UsbOperationResult<T>(T Value, long BytesTransferred);
    private sealed record UsbOperationOutcome<T>(bool Success, T? Value);

    /// <summary>Regenerates localized snapshots (file lists, status) when the UI language changes.</summary>
    private async void OnLanguageChanged()
    {
        OnPropertyChanged(nameof(StatusSelection));
        await RefreshPcFilesAsync();
        await RefreshGp32Async();
        if (IsConnected)
            await GetInfoAsync();
        else
            StatusMessage = Services.LocalizedStrings.Instance["Msg_OfflineReady"];
    }

    private void LoadMockGp32()
    {
        Gp32Files.Clear();
        var mock = new (string name, bool isDir, long size)[]
        {
            ("GAME", true, 0), ("GPSYS", true, 0), ("GPMM", true, 0),
            ("GPETC", true, 0), ("MP3", true, 0), ("OGG", true, 0), ("MOVIE", true, 0),
            ("DONKEY~1.7Z", false, 29230), ("TEST", true, 0),
        };
        foreach (var (name, isDir, size) in mock)
            Gp32Files.Add(new FileDisplayItem
            {
                Name = name,
                IsDirectory = isDir,
                Type = isDir ? Services.LocalizedStrings.Instance["Type_Folder"] : name[(name.LastIndexOf('.') + 1)..],
                SizeText = isDir ? "" : FormatSize(size),
                FullPath = CombineGpPath(Gp32CurrentPath, name),
                IconSource = ShellIconProvider.GetForName(name, isDir)
            });
        SmcInfoText = Services.LocalizedStrings.Instance["Msg_MockSmc"];
        ApplyGpSort();
    }

    [RelayCommand]
    private async Task ConnectAsync()
    {
        if (IsConnected)
        {
            await DisconnectAsync();
            return;
        }

        await _usbQueue.WaitAsync();
        try
        {
            StatusMessage = Services.LocalizedStrings.Instance["Msg_Connecting"];
            _usb.VerboseHexDump = UsbDebugLoggingEnabled;

            await Task.Run(() => _usb.Connect());
            _protocol = new Gp32Protocol(_usb);

            var info = await Task.Run(() => _protocol.GetInfo());
            var entries = await Task.Run(() => _protocol.DirList(Gp32CurrentPath));

            IsConnected = true;
            IsOfflineMode = false;
            _reconnectRequired = false;
            SmcInfoText = Services.LocalizedStrings.Fmt("Msg_SmcCapacity", info.Capacity / 1024.0 / 1024, info.BytesFree / 1024.0);
            UpdateGp32Files(entries);
            StatusMessage = Services.LocalizedStrings.Instance["Msg_Connected"];
        }
        catch (Exception ex)
        {
            StatusMessage = Services.LocalizedStrings.Fmt("Msg_Error", ex.Message);
            await DisconnectAsync(showStatus: false, useQueue: false);
        }
        finally
        {
            _usbQueue.Release();
        }
    }

    private async Task DisconnectAsync(bool showStatus = true, bool useQueue = true)
    {
        if (useQueue)
            await _usbQueue.WaitAsync();

        try
        {
            var proto = _protocol;
            _protocol = null;
            IsConnected = false;
            IsOfflineMode = true;

            if (proto is not null)
            {
                try
                {
                    await Task.Run(() => proto.EndLinkMode());
                }
                catch (Exception ex)
                {
                    StatusMessage = Services.LocalizedStrings.Fmt("Msg_DisconnectedIncomplete", ex.Message);
                }
            }

            _usb.Dispose();
            LoadMockGp32();
            if (showStatus)
                StatusMessage = Services.LocalizedStrings.Instance["Msg_Disconnected"];
        }
        finally
        {
            if (useQueue)
                _usbQueue.Release();
        }
    }

    [RelayCommand]
    private async Task GetInfoAsync()
    {
        var outcome = await ExecuteUsbOperationAsync(
            command: "info",
            path: Gp32CurrentPath,
            startMessage: Services.LocalizedStrings.Instance["Msg_ReadingSmc"],
            work: async protocol =>
            {
                var info = await Task.Run(protocol.GetInfo);
                return new UsbOperationResult<SmcInfo>(info, 0);
            });

        if (!outcome.Success || outcome.Value is null)
            return;

        var info = outcome.Value;
        SmcInfoText = Services.LocalizedStrings.Fmt("Msg_SmcCapacity2", info.Capacity / 1024.0 / 1024, info.BytesFree / 1024.0);
        StatusMessage = Services.LocalizedStrings.Instance["Msg_SmcUpdated"];
    }

    [RelayCommand]
    private async Task GetIdsAsync()
    {
        var outcome = await ExecuteUsbOperationAsync(
            command: "ids",
            path: Gp32CurrentPath,
            startMessage: Services.LocalizedStrings.Instance["Msg_ReadingIds"],
            work: async protocol =>
            {
                var ids = await Task.Run(protocol.GetIds);
                return new UsbOperationResult<Gp32Ids>(ids, 0);
            });

        if (!outcome.Success || outcome.Value is null)
            return;

        StatusMessage = Services.LocalizedStrings.Fmt("Msg_PduId", outcome.Value.PduId, outcome.Value.User);
    }

    [RelayCommand]
    private async Task EndLinkAsync()
    {
        var outcome = await ExecuteUsbOperationAsync(
            command: "end-link",
            path: Gp32CurrentPath,
            startMessage: Services.LocalizedStrings.Instance["Msg_EndingLink"],
            work: async protocol =>
            {
                await Task.Run(protocol.EndLinkMode);
                return new UsbOperationResult<bool>(true, 0);
            });

        if (outcome.Success)
            StatusMessage = Services.LocalizedStrings.Instance["Msg_LinkEnded"];
    }

    [RelayCommand]
    private Task NavigatePc() => RefreshPcFilesAsync();

    [RelayCommand]
    private async Task PcFilesOpen()
    {
        if (SelectedPcFile is null) return;
        if (SelectedPcFile.IsDirectory)
        {
            PcCurrentPath = SelectedPcFile.FullPath;
            await RefreshPcFilesAsync();
        }
    }

    private int _pcRefreshGeneration;

    /// <summary>
    /// Loads the PC panel. Disk enumeration and sorting run on the thread pool; only the list
    /// population and the shell icons (cached per extension, like Explorer) run on the UI thread,
    /// so a folder with thousands of files no longer freezes the window.
    /// </summary>
    private async Task RefreshPcFilesAsync()
    {
        var generation = ++_pcRefreshGeneration;
        var path = PcCurrentPath;

        try
        {
            if (string.Equals(path, PcDrivesLevelPath, StringComparison.Ordinal))
            {
                PcFiles.Clear();
                foreach (var drive in DriveInfo.GetDrives().OrderBy(d => d.Name))
                {
                    PcFiles.Add(new FileDisplayItem
                    {
                        Name = drive.Name,
                        Type = Services.LocalizedStrings.Instance["Type_Drive"],
                        IsDirectory = true,
                        FullPath = drive.RootDirectory.FullName,
                        IconSource = ShellIconProvider.GetForPath(drive.RootDirectory.FullName, true)
                    });
                }

                ApplyPcSort();
                return;
            }

            if (!Directory.Exists(path)) return;

            var folderType = Services.LocalizedStrings.Instance["Type_Folder"];
            var (parent, dirs, files) = await Task.Run(() =>
            {
                var dir = new DirectoryInfo(path);
                var directories = dir.GetDirectories()
                    .Select(d => new FileDisplayItem
                    {
                        Name = d.Name, Type = folderType, IsDirectory = true, FullPath = d.FullName,
                        Date = d.LastWriteTime,
                        DateText = d.LastWriteTime.ToString("dd/MM/yyyy HH:mm")
                    })
                    .ToList();

                var fileRows = dir.GetFiles()
                    .Select(f => new FileDisplayItem
                    {
                        Name = f.Name,
                        Type = f.Extension.ToUpperInvariant().TrimStart('.'),
                        SizeText = FormatSize(f.Length),
                        SizeBytes = f.Length,
                        FullPath = f.FullName,
                        Date = f.LastWriteTime,
                        DateText = f.LastWriteTime.ToString("dd/MM/yyyy HH:mm")
                    })
                    .ToList();

                return (dir.Parent?.FullName, directories, fileRows);
            });

            // A newer navigation (another click) superseded this listing: drop it.
            if (generation != _pcRefreshGeneration)
                return;

            PcFiles.Clear();
            PcFiles.Add(parent is not null
                ? new FileDisplayItem
                {
                    Name = "..", Type = folderType, IsDirectory = true, FullPath = parent,
                    IsParentEntry = true,
                    IconSource = ShellIconProvider.GetForPath(parent, true)
                }
                : new FileDisplayItem
                {
                    Name = "..", Type = Services.LocalizedStrings.Instance["Type_Computer"], IsDirectory = true,
                    FullPath = PcDrivesLevelPath, IsParentEntry = true,
                    IconSource = ShellIconProvider.GetForName("..", true)
                });

            foreach (var d in dirs)
            {
                d.IconSource = ShellIconProvider.GetForPath(d.FullPath, true);
                PcFiles.Add(d);
            }

            foreach (var f in files)
            {
                f.IconSource = ShellIconProvider.GetForFile(f.FullPath);
                PcFiles.Add(f);
            }

            ApplyPcSort();
            StartPcFxeIconLoad();
        }
        catch (Exception ex) { StatusMessage = ex.Message; }
    }

    [RelayCommand]
    private async Task RefreshGp32Async()
    {
        if (_protocol is null)
        {
            LoadMockGp32();
            StatusMessage = Services.LocalizedStrings.Instance["Msg_MockOffline"];
            return;
        }

        var outcome = await ExecuteUsbOperationAsync(
            command: "ls",
            path: Gp32CurrentPath,
            startMessage: Services.LocalizedStrings.Fmt("Msg_ReadingDir", Gp32CurrentPath),
            work: async protocol =>
            {
                var entries = await Task.Run(() => protocol.DirList(Gp32CurrentPath));
                return new UsbOperationResult<List<FileEntry>>(entries, 0);
            });

        if (!outcome.Success || outcome.Value is null)
            return;

        UpdateGp32Files(outcome.Value);
        StatusMessage = Services.LocalizedStrings.Fmt("Msg_Gp32Items", outcome.Value.Count, Gp32CurrentPath);
    }

    [RelayCommand]
    private Task NavigateGp32Async() => RefreshGp32Async();

    [RelayCommand]
    private async Task Gp32FilesOpenAsync()
    {
        if (SelectedGp32File is null) return;
        if (SelectedGp32File.IsDirectory)
        {
            Gp32CurrentPath = SelectedGp32File.FullPath;
            await RefreshGp32Async();
        }
    }

    [RelayCommand]
    private async Task UploadAsync()
    {
        if (SelectedPcFile is null || SelectedPcFile.IsDirectory) return;

        var targetName = Gp32Protocol.ConvertTo83(SelectedPcFile.Name);
        var targetPath = CombineGpPath(Gp32CurrentPath, targetName);

        var listing = await ExecuteUsbOperationAsync(
            command: "ls",
            path: Gp32CurrentPath,
            startMessage: Services.LocalizedStrings.Instance["Msg_CheckingDest"],
            work: async protocol =>
            {
                var entries = await Task.Run(() => protocol.DirList(Gp32CurrentPath));
                return new UsbOperationResult<List<FileEntry>>(entries, 0);
            });
        if (!listing.Success || listing.Value is null)
            return;

        var existing = listing.Value.FirstOrDefault(e =>
            !e.IsDirectory && string.Equals(e.Name, targetName, StringComparison.Ordinal));
        if (existing is not null)
        {
            var overwriteDialog = new ContentDialog
            {
                Title = Services.LocalizedStrings.Instance["Dlg_OverwriteTitle"],
                Content = $"Il file '{existing.Name}' esiste già su GP32.\nSovrascrivere?",
                PrimaryButtonText = Services.LocalizedStrings.Instance["Dlg_Overwrite"],
                CloseButtonText = Services.LocalizedStrings.Instance["Dlg_Cancel"],
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = App.MainWindowRef!.Content.XamlRoot
            };

            if (await overwriteDialog.ShowAsync() != ContentDialogResult.Primary)
            {
                StatusMessage = Services.LocalizedStrings.Instance["Msg_UploadCancelled"];
                return;
            }
        }

        ProgressValue = 0;
        var sourceInfo = new FileInfo(SelectedPcFile.FullPath);
        var upload = await ExecuteUsbOperationAsync(
            command: "put",
            path: targetPath,
            startMessage: Services.LocalizedStrings.Fmt("Msg_UploadStart", SelectedPcFile.Name),
            work: async protocol =>
            {
                var data = await File.ReadAllBytesAsync(SelectedPcFile.FullPath);
                await protocol.PutDataAsync(data, Gp32CurrentPath, targetName, new Progress<long>(b => ProgressValue = b));
                return new UsbOperationResult<bool>(true, sourceInfo.Length);
            });

        if (!upload.Success)
            return;

        RememberGp32Header(sourceInfo.FullName, targetPath, sourceInfo.Length);
        StatusMessage = $"{SelectedPcFile.Name} caricato.";
        await RefreshGp32Async();
    }

    [RelayCommand]
    private async Task DownloadAsync()
    {
        if (SelectedGp32File is null || SelectedGp32File.IsDirectory) return;

        var destPath = Path.Combine(PcCurrentPath, SelectedGp32File.Name);
        long transferred = 0;
        ProgressValue = 0;
        var download = await ExecuteUsbOperationAsync(
            command: "get",
            path: SelectedGp32File.FullPath,
            startMessage: Services.LocalizedStrings.Fmt("Msg_DownloadStart", SelectedGp32File.Name),
            work: async protocol =>
            {
                await using var fs = File.Create(destPath);
                await protocol.GetFileAsync(SelectedGp32File.FullPath, fs, new Progress<long>(b =>
                {
                    transferred = b;
                    ProgressValue = b;
                }));
                return new UsbOperationResult<bool>(true, transferred);
            });

        if (!download.Success)
            return;

        RememberGp32Header(destPath, SelectedGp32File.FullPath, transferred);
        StatusMessage = $"{SelectedGp32File.Name} scaricato.";
        await RefreshPcFilesAsync();
    }

    [RelayCommand]
    private async Task MkDirAsync()
    {
        var dialog = new ContentDialog
        {
            Title = Services.LocalizedStrings.Instance["Dlg_NewFolderTitle"],
            PrimaryButtonText = Services.LocalizedStrings.Instance["Dlg_Create"],
            CloseButtonText = Services.LocalizedStrings.Instance["Dlg_Cancel"],
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = App.MainWindowRef!.Content.XamlRoot
        };
        var tb = new TextBox { PlaceholderText = Services.LocalizedStrings.Instance["Dlg_NewFolderPlaceholder"], Text = "NEWFOLDER" };
        dialog.Content = tb;
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        var name = tb.Text.Trim();
        if (string.IsNullOrEmpty(name)) return;

        var path = CombineGpPath(Gp32CurrentPath, name);
        var mkdir = await ExecuteUsbOperationAsync(
            command: "mkdir",
            path: path,
            startMessage: Services.LocalizedStrings.Fmt("Msg_MkdirStart", name),
            work: async protocol =>
            {
                await Task.Run(() => protocol.MkDir(path));
                return new UsbOperationResult<bool>(true, 0);
            });

        if (!mkdir.Success)
            return;

        StatusMessage = Services.LocalizedStrings.Fmt("Msg_MkdirDone", name);
        await RefreshGp32Async();
    }

    [RelayCommand]
    private async Task DeleteAsync()
    {
        if (SelectedGp32File is null) return;
        var item = SelectedGp32File;

        var dialog = new ContentDialog
        {
            Title = Services.LocalizedStrings.Instance[item.IsDirectory ? "Dlg_DeleteDirTitle" : "Dlg_DeleteFileTitle"],
            Content = item.IsDirectory
                ? Services.LocalizedStrings.Fmt("Dlg_DeleteDirBody", item.Name)
                : Services.LocalizedStrings.Fmt("Dlg_DeleteFileBody", item.Name),
            PrimaryButtonText = Services.LocalizedStrings.Instance["Dlg_Delete"],
            CloseButtonText = Services.LocalizedStrings.Instance["Dlg_Cancel"],
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = App.MainWindowRef!.Content.XamlRoot
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
            return;

        var command = item.IsDirectory ? "rmdir" : "rm";
        var deletion = await ExecuteUsbOperationAsync(
            command: command,
            path: item.FullPath,
            startMessage: Services.LocalizedStrings.Fmt("Msg_DeleteStart", item.Name),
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

        StatusMessage = $"{item.Name} eliminato.";
        await RefreshGp32Async();
    }

    [RelayCommand]
    private async Task RunFileAsync()
    {
        if (SelectedGp32File is null) return;

        var run = await ExecuteUsbOperationAsync(
            command: "run",
            path: SelectedGp32File.FullPath,
            startMessage: Services.LocalizedStrings.Fmt("Msg_RunStart", SelectedGp32File.Name),
            work: async protocol =>
            {
                await Task.Run(() => protocol.RunFile(SelectedGp32File.FullPath));
                return new UsbOperationResult<bool>(true, 0);
            });

        if (!run.Success)
            return;

        StatusMessage = $"▶ {SelectedGp32File.Name}";
    }

    private void UpdateGp32Files(IReadOnlyCollection<FileEntry> entries)
    {
        Gp32Files.Clear();
        if (Gp32CurrentPath.Length > 4)
        {
            Gp32Files.Add(new FileDisplayItem
            {
                Name = "..",
                Type = Services.LocalizedStrings.Instance["Type_Folder"],
                IsDirectory = true,
                IsParentEntry = true,
                FullPath = GetParentGpPath(Gp32CurrentPath),
                IconSource = ShellIconProvider.GetForName("..", true)
            });
        }

        foreach (var e in entries)
        {
            Gp32Files.Add(new FileDisplayItem
            {
                Name = e.Name,
                Type = e.IsDirectory ? Services.LocalizedStrings.Instance["Type_Folder"] : Services.LocalizedStrings.Instance["Type_File"],
                SizeText = e.IsDirectory ? "" : FormatSize(e.Size),
                SizeBytes = e.Size,
                IsDirectory = e.IsDirectory,
                FullPath = CombineGpPath(Gp32CurrentPath, e.Name),
                IconSource = ShellIconProvider.GetForName(e.Name, e.IsDirectory)
            });
        }

        ApplyGpSort();
        ApplyCachedGp32Icons();
    }

    private async Task<UsbOperationOutcome<T>> ExecuteUsbOperationAsync<T>(
        string command,
        string path,
        string startMessage,
        Func<Gp32Protocol, Task<UsbOperationResult<T>>> work)
    {
        if (_protocol is null)
        {
            StatusMessage = Services.LocalizedStrings.Instance["Msg_NotConnected"];
            return new UsbOperationOutcome<T>(false, default);
        }

        if (_reconnectRequired)
        {
            StatusMessage = Services.LocalizedStrings.Instance["Msg_UsbUncertain"];
            return new UsbOperationOutcome<T>(false, default);
        }

        await _usbQueue.WaitAsync();
        _usb.VerboseHexDump = UsbDebugLoggingEnabled;
        StatusMessage = startMessage;
        var stopwatch = Stopwatch.StartNew();
        var diagStart = _usb.DiagLog.Count;
        var bytesTransferred = 0L;
        var outcome = "ok";

        try
        {
            var result = await work(_protocol);
            bytesTransferred = result.BytesTransferred;
            return new UsbOperationOutcome<T>(true, result.Value);
        }
        catch (Exception ex)
        {
            outcome = $"errore: {ex.Message}";
            if (RequiresReconnect(ex))
            {
                _reconnectRequired = true;
                await DisconnectAsync(showStatus: false, useQueue: false);
                StatusMessage = Services.LocalizedStrings.Fmt("Msg_UsbError", ex.Message);
            }
            else
            {
                StatusMessage = $"{command}: {ex.Message}";
            }

            return new UsbOperationOutcome<T>(false, default);
        }
        finally
        {
            stopwatch.Stop();
            await AppendTransferLogAsync(command, path, bytesTransferred, outcome, stopwatch.Elapsed, diagStart);
            _usbQueue.Release();
        }
    }

    private bool RequiresReconnect(Exception ex)
    {
        var message = ex.Message;
        return message.Contains("0xFE", StringComparison.OrdinalIgnoreCase) ||
               message.Contains("timeout", StringComparison.OrdinalIgnoreCase) ||
               message.Contains("timed out", StringComparison.OrdinalIgnoreCase) ||
               message.Contains("error 121", StringComparison.OrdinalIgnoreCase);
    }

    private async Task AppendTransferLogAsync(
        string command,
        string path,
        long bytesTransferred,
        string outcome,
        TimeSpan duration,
        int diagStart)
    {
        var line =
            $"{DateTimeOffset.Now:O} | command={command} | path={path} | bytes={bytesTransferred} | outcome={outcome} | duration_ms={duration.TotalMilliseconds:F0}";
        AppendUiLog($"command={command} | path={path} | bytes={bytesTransferred} | outcome={outcome} | duration_ms={duration.TotalMilliseconds:F0}");
        try
        {
            await File.AppendAllTextAsync(_transferLogPath, line + Environment.NewLine);

            if (!UsbDebugLoggingEnabled)
                return;

            var debug = new StringBuilder()
                .AppendLine(line)
                .AppendLine("debug:");
            foreach (var diag in _usb.DiagLog.Skip(diagStart))
                debug.AppendLine($"  {diag}");
            debug.AppendLine();
            await File.AppendAllTextAsync(_transferDebugLogPath, debug.ToString());
        }
        catch (IOException ex)
        {
            AppendUiLog($"log file error: {ex.Message}");
            StatusMessage = $"{StatusMessage} (log trasferimento non salvato: {ex.Message})";
        }
        catch (UnauthorizedAccessException ex)
        {
            AppendUiLog($"log file error: {ex.Message}");
            StatusMessage = $"{StatusMessage} (log trasferimento non salvato: {ex.Message})";
        }
    }

    private void LoadLogPreview()
    {
        try
        {
            if (!File.Exists(_transferLogPath))
                return;

            foreach (var line in File.ReadLines(_transferLogPath).TakeLast(200))
                EnqueueUiLogLine(line);

            LogText = string.Join(Environment.NewLine, _uiLogLines);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private void AppendUiLog(string message)
    {
        EnqueueUiLogLine($"{DateTime.Now:HH:mm:ss} {message}");
        LogText = string.Join(Environment.NewLine, _uiLogLines);
    }

    private void EnqueueUiLogLine(string line)
    {
        _uiLogLines.Enqueue(line);
        while (_uiLogLines.Count > MaxUiLogLines)
            _uiLogLines.Dequeue();
    }

    private static string CombineGpPath(string dir, string name)
    {
        var d = dir.Replace('/', '\\');
        if (!d.EndsWith('\\')) d += '\\';
        return d + name;
    }

    private static string GetParentGpPath(string path)
    {
        var p = path.TrimEnd('\\');
        int idx = p.LastIndexOf('\\');
        return idx <= 3 ? @"gp:\" : p[..(idx + 1)];
    }

    public static string FormatSize(long bytes) => bytes switch
    {
        >= 1024 * 1024 => $"{bytes / 1024.0 / 1024:F1} MiB",
        >= 1024 => $"{bytes / 1024.0:F1} KiB",
        _ => $"{bytes} B"
    };
}

internal static class ShellIconProvider
{
    private static readonly Dictionary<string, ImageSource> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object CacheLock = new();

    // Files whose icon is file-specific (an embedded icon), not shared by extension.
    private static readonly HashSet<string> PerPathExtensions = new(StringComparer.OrdinalIgnoreCase) { ".exe", ".lnk", ".ico" };

    // A folder can hold thousands of files: the cache is per extension, so the cap only matters
    // after browsing many folders full of per-path executables. Clearing is cheap (icons reload).
    private const int MaxCacheEntries = 4096;

    private const uint FileAttributeDirectory = 0x10;
    private const uint FileAttributeNormal = 0x80;

    private const uint ShgfiIcon = 0x100;
    private const uint ShgfiSmallIcon = 0x1;
    private const uint ShgfiUseFileAttributes = 0x10;

    public static ImageSource GetForPath(string fullPath, bool isDirectory)
    {
        if (isDirectory)
            return GetOrCreate($"path:{fullPath}", () => LoadBestIconForPath(fullPath, isDirectory: true));

        var key = $"path:{fullPath}";
        return GetOrCreate(key, () => LoadBestIconForPath(fullPath, isDirectory: false));
    }

    /// <summary>
    /// Icon for a file in a listing: files of the same extension share one cached icon, like Explorer.
    /// Only formats with an embedded per-file icon (.exe, .lnk, .ico) are loaded per path.
    /// </summary>
    public static ImageSource GetForFile(string fullPath)
    {
        var extension = Path.GetExtension(fullPath);
        if (!string.IsNullOrEmpty(extension) && PerPathExtensions.Contains(extension))
            return GetForPath(fullPath, isDirectory: false);

        var key = $"ext:{NormalizeExtension(extension ?? string.Empty)}";
        return GetOrCreate(key, () =>
        {
            try
            {
                return LoadIcon(NormalizeExtension(extension ?? string.Empty), FileAttributeNormal, useFileAttributes: true);
            }
            catch
            {
                return LoadBestIconForPath(fullPath, isDirectory: false);
            }
        });
    }

    public static ImageSource GetForName(string name, bool isDirectory)
    {
        if (isDirectory || string.Equals(name, "..", StringComparison.Ordinal))
        {
            return GetOrCreate("probe:dir", () =>
            {
                var folderProbePath = EnsureProbeFolderPath();
                return LoadBestIconForPath(folderProbePath, isDirectory: true);
            });
        }

        var extension = Path.GetExtension(name);
        if (string.IsNullOrWhiteSpace(extension))
            extension = ".bin";

        var key = $"probe:{extension}";
        return GetOrCreate(key, () =>
        {
            try
            {
                var normalizedExtension = NormalizeExtension(extension);
                return LoadIcon(normalizedExtension, FileAttributeNormal, useFileAttributes: true);
            }
            catch
            {
                var fileProbePath = EnsureProbeFilePath(extension);
                return LoadBestIconForPath(fileProbePath, isDirectory: false);
            }
        });
    }

    private static ImageSource GetOrCreate(string key, Func<ImageSource> factory)
    {
        lock (CacheLock)
        {
            if (Cache.TryGetValue(key, out var cached))
                return cached;
        }

        var created = factory();
        lock (CacheLock)
        {
            if (Cache.Count >= MaxCacheEntries)
                Cache.Clear();
            if (!Cache.ContainsKey(key))
                Cache[key] = created;
            return Cache[key];
        }
    }

    public static void ClearCache()
    {
        lock (CacheLock)
            Cache.Clear();
    }

    private static ImageSource LoadIcon(string path, uint attributes, bool useFileAttributes)
    {
        var flags = ShgfiIcon | ShgfiSmallIcon | (useFileAttributes ? ShgfiUseFileAttributes : 0);
        SHFILEINFOW info = default;
        var result = SHGetFileInfo(path, attributes, out info, (uint)Marshal.SizeOf<SHFILEINFOW>(), flags);
        if (result == IntPtr.Zero || info.hIcon == IntPtr.Zero)
            throw new InvalidOperationException($"Impossibile leggere l'icona shell per '{path}'.");

        try
        {
            return ConvertHIconToImageSource(info.hIcon);
        }
        finally
        {
            _ = DestroyIcon(info.hIcon);
        }
    }

    private static ImageSource LoadBestIconForPath(string fullPath, bool isDirectory)
    {
        if (isDirectory)
        {
            try
            {
                return LoadIcon(fullPath, FileAttributeDirectory, useFileAttributes: false);
            }
            catch
            {
                return LoadThumbnailIcon(fullPath, isDirectory: true);
            }
        }

        try
        {
            return LoadIcon(fullPath, FileAttributeNormal, useFileAttributes: false);
        }
        catch
        {
            return LoadThumbnailIcon(fullPath, isDirectory: false);
        }
    }

    private static string EnsureProbeFilePath(string extension)
    {
        var safeExtension = NormalizeExtension(extension);

        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GP32.Link.WinUI", "assets", "mime-probes");
        Directory.CreateDirectory(root);
        var probePath = Path.Combine(root, $"probe{safeExtension}");
        if (!File.Exists(probePath))
            File.WriteAllBytes(probePath, Array.Empty<byte>());

        return probePath;
    }

    private static string EnsureProbeFolderPath()
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GP32.Link.WinUI", "assets", "mime-probes");
        var probeFolder = Path.Combine(root, "folder-probe");
        Directory.CreateDirectory(probeFolder);
        return probeFolder;
    }

    private static string NormalizeExtension(string extension)
    {
        var safeExtension = new string(extension.Where(ch => char.IsLetterOrDigit(ch) || ch == '.').ToArray());
        if (string.IsNullOrWhiteSpace(safeExtension) || safeExtension == ".")
            safeExtension = ".bin";
        if (!safeExtension.StartsWith('.'))
            safeExtension = "." + safeExtension;
        return safeExtension;
    }

    private static ImageSource LoadThumbnailIcon(string fullPath, bool isDirectory)
    {
        StorageItemThumbnail? thumb = null;
        try
        {
            if (isDirectory)
            {
                var folder = StorageFolder.GetFolderFromPathAsync(fullPath).AsTask().GetAwaiter().GetResult();
                thumb = folder.GetThumbnailAsync(ThumbnailMode.ListView, 16, ThumbnailOptions.UseCurrentScale)
                    .AsTask().GetAwaiter().GetResult();
            }
            else
            {
                var file = StorageFile.GetFileFromPathAsync(fullPath).AsTask().GetAwaiter().GetResult();
                thumb = file.GetThumbnailAsync(ThumbnailMode.ListView, 16, ThumbnailOptions.UseCurrentScale)
                    .AsTask().GetAwaiter().GetResult();
            }

            if (thumb is null)
                throw new InvalidOperationException($"Impossibile leggere la thumbnail shell per '{fullPath}'.");

            var image = new BitmapImage();
            image.SetSource(thumb);
            return image;
        }
        finally
        {
            thumb?.Dispose();
        }
    }

    private static ImageSource ConvertHIconToImageSource(IntPtr hIcon)
    {
        using var bitmap = Bitmap.FromHicon(hIcon);
        using var stream = new MemoryStream();
        bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
        stream.Position = 0;
        var image = new BitmapImage();
        image.SetSource(stream.AsRandomAccessStream());
        return image;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(
        string pszPath,
        uint dwFileAttributes,
        out SHFILEINFOW psfi,
        uint cbFileInfo,
        uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFOW
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

}
