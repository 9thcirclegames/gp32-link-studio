using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GP32.Link.Core.Protocol;
using Microsoft.UI.Xaml;
using GP32.Link.Core.Localization;
using GP32.Link.Core.Ui;

namespace GP32.Link.WinUI.ViewModels;


public partial class MainViewModel : ObservableObject
{

    [ObservableProperty] private string _statusMessage = Services.LocalizedStrings.Instance[UiKeys.Msg_OfflineReady];
    [ObservableProperty] private double _progressValue;
    [ObservableProperty] private string _pcCurrentPath = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    [ObservableProperty] private string _gp32CurrentPath = GpPath.Root;
    [ObservableProperty] private BulkObservableCollection<FileDisplayItem> _pcFiles = new();
    [ObservableProperty] private BulkObservableCollection<FileDisplayItem> _gp32Files = new();
    [ObservableProperty] private FileDisplayItem? _selectedPcFile;
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand))]
    private FileDisplayItem? _selectedGp32File;
    [ObservableProperty] private bool _isConnected;
    [ObservableProperty] private bool _isOfflineMode = true;
    [ObservableProperty] private string _smcInfoText = Services.LocalizedStrings.Instance[UiKeys.Msg_SmcNotConnected];
    [ObservableProperty] private int _selectedPcCount;
    [ObservableProperty] private int _selectedGp32Count;
    [ObservableProperty] private bool _usbDebugLoggingEnabled;
    [ObservableProperty] private string _logText = "";

    private readonly LatestOperation _gp32Refresh = new();

    [ObservableProperty] private FileSortColumn _pcSortColumn = FileSortColumn.Name;
    [ObservableProperty] private bool _pcSortAscending = true;
    [ObservableProperty] private FileSortColumn _gpSortColumn = FileSortColumn.Name;
    [ObservableProperty] private bool _gpSortAscending = true;

    partial void OnIsOfflineModeChanged(bool value) =>
        OnPropertyChanged(nameof(OfflineBadgeVisibility));

    partial void OnUsbDebugLoggingEnabledChanged(bool value) => _session.VerboseHexDump = value;

    public Visibility OfflineBadgeVisibility =>
        IsOfflineMode ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Localized strings for XAML bindings: {Binding L[Key]}.</summary>
    public Services.LocalizedStrings L => Services.LocalizedStrings.Instance;

    /// <summary>Formatted selection counter for the status bar (localized).</summary>
    public string StatusSelection =>
        string.Format(Services.LocalizedStrings.Instance[UiKeys.Status_PcSel], SelectedPcCount, SelectedGp32Count);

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
    /// Replaces the collection with the sorted snapshot in one notification.
    /// </summary>
    private static void SortInPlace(BulkObservableCollection<FileDisplayItem> items, Comparison<FileDisplayItem> compare)
    {
        var sorted = items.ToList();
        sorted.Sort(compare);
        items.ReplaceAll(sorted);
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
        InitializeLog();
        InitializeUsb();
        _ = RefreshPcFilesAsync();
        LoadMockGp32();
    }

    /// <summary>Regenerates localized snapshots (file lists, status) when the UI language changes.</summary>
    private async void OnLanguageChanged()
    {
        try
        {
            OnPropertyChanged(nameof(StatusSelection));
            await RefreshPcFilesAsync();
            await RefreshGp32Async();
            if (IsConnected)
                await GetInfoAsync();
            else
                StatusMessage = Services.LocalizedStrings.Instance[UiKeys.Msg_OfflineReady];
        }
        catch (Exception ex)
        {
            StatusMessage = Services.ErrorText.Status(ex);
            LogLocalized(UiKeys.Log_UiHandlerError, nameof(OnLanguageChanged), ex.Message);
        }
    }

}
