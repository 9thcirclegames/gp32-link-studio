using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using GP32.Link.WinUI.ViewModels;
using System.Text.Json;
using System.Diagnostics;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace GP32.Link.WinUI.Views;

public sealed partial class MainWindow : Window, INotifyPropertyChanged
{
    private const double DefaultNameColumnWidth = 240;
    private const double DefaultTypeColumnWidth = 100;
    private const double DefaultSizeColumnWidth = 100;
    private const double DefaultDateColumnWidth = 140;
    private const double DefaultLogPanelHeight = 150;
    private const double MinLogPanelHeight = 90;

    private GridLength _pcNameColumnWidth = new(DefaultNameColumnWidth);
    private GridLength _pcTypeColumnWidth = new(DefaultTypeColumnWidth);
    private GridLength _pcSizeColumnWidth = new(DefaultSizeColumnWidth);
    private GridLength _pcDateColumnWidth = new(DefaultDateColumnWidth);
    private GridLength _gpNameColumnWidth = new(DefaultNameColumnWidth);
    private GridLength _gpTypeColumnWidth = new(DefaultTypeColumnWidth);
    private GridLength _gpSizeColumnWidth = new(DefaultSizeColumnWidth);
    private GridLength _gpDateColumnWidth = new(DefaultDateColumnWidth);
    private GridLength _logPanelHeight = new(DefaultLogPanelHeight);

    public GridLength PcNameColumnWidth { get => _pcNameColumnWidth; set => SetColumnWidth(ref _pcNameColumnWidth, value); }
    public GridLength PcTypeColumnWidth { get => _pcTypeColumnWidth; set => SetColumnWidth(ref _pcTypeColumnWidth, value); }
    public GridLength PcSizeColumnWidth { get => _pcSizeColumnWidth; set => SetColumnWidth(ref _pcSizeColumnWidth, value); }
    public GridLength PcDateColumnWidth { get => _pcDateColumnWidth; set => SetColumnWidth(ref _pcDateColumnWidth, value); }
    public GridLength GpNameColumnWidth { get => _gpNameColumnWidth; set => SetColumnWidth(ref _gpNameColumnWidth, value); }
    public GridLength GpTypeColumnWidth { get => _gpTypeColumnWidth; set => SetColumnWidth(ref _gpTypeColumnWidth, value); }
    public GridLength GpSizeColumnWidth { get => _gpSizeColumnWidth; set => SetColumnWidth(ref _gpSizeColumnWidth, value); }
    public GridLength GpDateColumnWidth { get => _gpDateColumnWidth; set => SetColumnWidth(ref _gpDateColumnWidth, value); }
    public GridLength LogPanelHeight { get => _logPanelHeight; set => SetColumnWidth(ref _logPanelHeight, value); }

    private string AppDataRootPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GP32.Link.WinUI");
    private string SettingsPath => Path.Combine(AppDataRootPath, "settings", "ui-columns.json");
    private bool _isResizingColumns;
    private bool _isResizingLogPanel;
    private string? _resizePair;
    private double _lastResizeX;
    private double _lastResizeY;
    private ScrollViewer? _pcListScrollViewer;
    private ScrollViewer? _gpListScrollViewer;
    private readonly TranslateTransform _pcHeaderTransform = new();
    private readonly TranslateTransform _gpHeaderTransform = new();
    public event PropertyChangedEventHandler? PropertyChanged;

    public MainWindow()
    {
        EnsureAppDataStructure();
        LoadColumnSettings();
        InitializeComponent();
        LoadSortSettings();
        SetupKeyboardAccelerators();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBorder);
        Root.Loaded += MainWindow_Loaded;
        Closed += MainWindow_Closed;
    }

    private MainViewModel Vm => (MainViewModel)Root.DataContext;

    private void SetupKeyboardAccelerators()
    {
        (VirtualKey key, Action action)[] accels =
        {
            (VirtualKey.F2, () => Vm.ConnectCommand.Execute(null)),
            (VirtualKey.F3, () => Vm.GetInfoCommand.Execute(null)),
            (VirtualKey.F4, () => Vm.GetIdsCommand.Execute(null)),
            (VirtualKey.F5, () => Vm.RefreshGp32Command.Execute(null)),
            (VirtualKey.F6, () => Vm.UploadCommand.Execute(null)),
            (VirtualKey.F7, () => Vm.DownloadCommand.Execute(null)),
            (VirtualKey.F8, () => Vm.MkDirCommand.Execute(null)),
            (VirtualKey.F9, () => Vm.RunFileCommand.Execute(null)),
            (VirtualKey.F10, () => Vm.EndLinkCommand.Execute(null)),
            (VirtualKey.Delete, () => Vm.DeleteCommand.Execute(null)),
        };
        foreach (var (key, action) in accels)
        {
            var acc = new KeyboardAccelerator { Key = key, Modifiers = VirtualKeyModifiers.None };
            acc.Invoked += (s, e) => { action(); e.Handled = true; };
            Root.KeyboardAccelerators.Add(acc);
        }

        var details = new KeyboardAccelerator { Key = VirtualKey.Enter, Modifiers = VirtualKeyModifiers.Menu };
        details.Invoked += (s, e) =>
        {
            if (Vm.ShowDetailsCommand.CanExecute(null))
                Vm.ShowDetailsCommand.Execute(null);
            e.Handled = true;
        };
        Root.KeyboardAccelerators.Add(details);
    }

    private void MainWindow_Closed(object sender, WindowEventArgs args)
    {
        Root.Loaded -= MainWindow_Loaded;
        DetachHeaderSyncEvents();
        SaveColumnSettings();
    }

    private void MainWindow_Loaded(object? sender, RoutedEventArgs e)
    {
        PcHeaderGrid.RenderTransform = _pcHeaderTransform;
        GpHeaderGrid.RenderTransform = _gpHeaderTransform;
        LogPanelRow.Height = LogPanelHeight;

        _pcListScrollViewer = FindDescendant<ScrollViewer>(PcList);
        _gpListScrollViewer = FindDescendant<ScrollViewer>(Gp32List);

        if (_pcListScrollViewer is not null)
            _pcListScrollViewer.ViewChanged += PcListScrollViewer_ViewChanged;
        if (_gpListScrollViewer is not null)
            _gpListScrollViewer.ViewChanged += GpListScrollViewer_ViewChanged;
    }

    private void DetachHeaderSyncEvents()
    {
        if (_pcListScrollViewer is not null)
            _pcListScrollViewer.ViewChanged -= PcListScrollViewer_ViewChanged;
        if (_gpListScrollViewer is not null)
            _gpListScrollViewer.ViewChanged -= GpListScrollViewer_ViewChanged;
    }

    private void PcListScrollViewer_ViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        if (sender is ScrollViewer sv)
            _pcHeaderTransform.X = -sv.HorizontalOffset;
    }

    private void GpListScrollViewer_ViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        if (sender is ScrollViewer sv)
            _gpHeaderTransform.X = -sv.HorizontalOffset;
    }

    private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T typedRoot)
            return typedRoot;

        var childCount = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < childCount; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            var found = FindDescendant<T>(child);
            if (found is not null)
                return found;
        }

        return null;
    }

    private void EnsureAppDataStructure()
    {
        Directory.CreateDirectory(AppDataRootPath);
        Directory.CreateDirectory(Path.Combine(AppDataRootPath, "settings"));
        Directory.CreateDirectory(Path.Combine(AppDataRootPath, "cache"));
        Directory.CreateDirectory(Path.Combine(AppDataRootPath, "assets"));
    }

    private void LoadColumnSettings()
    {
        try
        {
            if (!File.Exists(SettingsPath))
                return;

            var json = File.ReadAllText(SettingsPath);
            var settings = JsonSerializer.Deserialize<ColumnSettings>(json);
            if (settings is null)
                return;

            if (settings.PcNameWidth > 80) PcNameColumnWidth = new GridLength(settings.PcNameWidth);
            if (settings.PcTypeWidth > 60) PcTypeColumnWidth = new GridLength(settings.PcTypeWidth);
            if (settings.PcSizeWidth > 60) PcSizeColumnWidth = new GridLength(settings.PcSizeWidth);
            if (settings.PcDateWidth > 80) PcDateColumnWidth = new GridLength(settings.PcDateWidth);
            if (settings.GpNameWidth > 80) GpNameColumnWidth = new GridLength(settings.GpNameWidth);
            if (settings.GpTypeWidth > 60) GpTypeColumnWidth = new GridLength(settings.GpTypeWidth);
            if (settings.GpSizeWidth > 60) GpSizeColumnWidth = new GridLength(settings.GpSizeWidth);
            if (settings.GpDateWidth > 80) GpDateColumnWidth = new GridLength(settings.GpDateWidth);
            if (settings.LogPanelHeight > MinLogPanelHeight) LogPanelHeight = new GridLength(settings.LogPanelHeight);
        }
        catch
        {
            PcNameColumnWidth = new GridLength(DefaultNameColumnWidth);
            PcTypeColumnWidth = new GridLength(DefaultTypeColumnWidth);
            PcSizeColumnWidth = new GridLength(DefaultSizeColumnWidth);
            PcDateColumnWidth = new GridLength(DefaultDateColumnWidth);
            GpNameColumnWidth = new GridLength(DefaultNameColumnWidth);
            GpTypeColumnWidth = new GridLength(DefaultTypeColumnWidth);
            GpSizeColumnWidth = new GridLength(DefaultSizeColumnWidth);
            GpDateColumnWidth = new GridLength(DefaultDateColumnWidth);
            LogPanelHeight = new GridLength(DefaultLogPanelHeight);
            Debug.WriteLine("Impossibile leggere ui-columns.json, uso default.");
        }
    }

    private void SaveColumnSettings()
    {
        try
        {
            var settings = new ColumnSettings
            {
                PcNameWidth = PcNameColumnWidth.Value,
                PcTypeWidth = PcTypeColumnWidth.Value,
                PcSizeWidth = PcSizeColumnWidth.Value,
                PcDateWidth = PcDateColumnWidth.Value,
                GpNameWidth = GpNameColumnWidth.Value,
                GpTypeWidth = GpTypeColumnWidth.Value,
                GpSizeWidth = GpSizeColumnWidth.Value,
                GpDateWidth = GpDateColumnWidth.Value,
                LogPanelHeight = LogPanelHeight.Value,
                PcSortColumn = Vm.PcSortColumn.ToString(),
                PcSortAscending = Vm.PcSortAscending,
                GpSortColumn = Vm.GpSortColumn.ToString(),
                GpSortAscending = Vm.GpSortAscending
            };
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(settings));
        }
        catch
        {
            Debug.WriteLine("Impossibile salvare ui-columns.json.");
        }
    }

    // The ViewModel is created by the XAML, so the sort settings can only be applied
    // after InitializeComponent: the lists are loaded asynchronously afterwards and
    // pick the sort up on their own.
    private void LoadSortSettings()
    {
        try
        {
            if (!File.Exists(SettingsPath))
                return;

            var settings = JsonSerializer.Deserialize<ColumnSettings>(File.ReadAllText(SettingsPath));
            if (settings is null)
                return;

            if (Enum.TryParse(settings.PcSortColumn, out ViewModels.FileSortColumn pcColumn))
                Vm.PcSortColumn = pcColumn;
            if (settings.PcSortAscending is { } pcAscending)
                Vm.PcSortAscending = pcAscending;
            if (Enum.TryParse(settings.GpSortColumn, out ViewModels.FileSortColumn gpColumn))
                Vm.GpSortColumn = gpColumn;
            if (settings.GpSortAscending is { } gpAscending)
                Vm.GpSortAscending = gpAscending;
        }
        catch
        {
            Debug.WriteLine("Impossibile leggere l'ordinamento da ui-columns.json, uso default.");
        }
    }

    private void PcHeader_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string column })
            Vm.SortPcCommand.Execute(column);
        e.Handled = true;
    }

    private void GpHeader_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string column })
            Vm.SortGpCommand.Execute(column);
        e.Handled = true;
    }

    private void PcPath_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
        => Vm.NavigatePcCommand.Execute(null);

    private void ColumnResizer_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not FrameworkElement handle || handle.Tag is not string pair)
            return;

        _isResizingColumns = true;
        _resizePair = pair;
        _lastResizeX = e.GetCurrentPoint(Root).Position.X;
        handle.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void ColumnResizer_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isResizingColumns || _resizePair is null)
            return;

        var currentX = e.GetCurrentPoint(Root).Position.X;
        var delta = currentX - _lastResizeX;
        _lastResizeX = currentX;
        ResizeColumns(_resizePair, delta);
        e.Handled = true;
    }

    private void ColumnResizer_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (sender is UIElement handle)
            handle.ReleasePointerCaptures();

        _isResizingColumns = false;
        _resizePair = null;
        e.Handled = true;
    }

    private void LogResizer_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not UIElement handle)
            return;

        _isResizingLogPanel = true;
        _lastResizeY = e.GetCurrentPoint(Root).Position.Y;
        handle.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void LogResizer_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isResizingLogPanel)
            return;

        var currentY = e.GetCurrentPoint(Root).Position.Y;
        var delta = currentY - _lastResizeY;
        _lastResizeY = currentY;
        // Handle sits ABOVE the log: dragging UP (negative delta) must GROW the panel
        LogPanelHeight = ResizeSingle(LogPanelHeight, -delta, MinLogPanelHeight);
        LogPanelRow.Height = LogPanelHeight;
        e.Handled = true;
    }

    private void LogResizer_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (sender is UIElement handle)
            handle.ReleasePointerCaptures();

        _isResizingLogPanel = false;
        e.Handled = true;
    }

    private void LogResizer_ManipulationDelta(object sender, ManipulationDeltaRoutedEventArgs e)
    {
        var deltaY = e.Delta.Translation.Y;
        if (Math.Abs(deltaY) < 0.1)
            return;

        // Handle sits ABOVE the log: dragging UP (negative delta) must GROW the panel
        LogPanelHeight = ResizeSingle(LogPanelHeight, -deltaY, MinLogPanelHeight);
        LogPanelRow.Height = LogPanelHeight;
        e.Handled = true;
    }

    private void ResizeColumns(string pair, double delta)
    {
        switch (pair)
        {
            case "PcNameType":
                PcNameColumnWidth = ResizeSingle(PcNameColumnWidth, delta, 120);
                break;
            case "PcTypeSize":
                PcTypeColumnWidth = ResizeSingle(PcTypeColumnWidth, delta, 70);
                break;
            case "PcSizeDate":
                PcSizeColumnWidth = ResizeSingle(PcSizeColumnWidth, delta, 70);
                break;
            case "GpNameType":
                GpNameColumnWidth = ResizeSingle(GpNameColumnWidth, delta, 120);
                break;
            case "GpTypeSize":
                GpTypeColumnWidth = ResizeSingle(GpTypeColumnWidth, delta, 70);
                break;
            case "GpSizeDate":
                GpSizeColumnWidth = ResizeSingle(GpSizeColumnWidth, delta, 70);
                break;
        }
    }

    private static GridLength ResizeSingle(GridLength width, double delta, double minWidth)
    {
        return new GridLength(Math.Max(minWidth, width.Value + delta));
    }

    private void SetColumnWidth(ref GridLength field, GridLength value, [CallerMemberName] string? propertyName = null)
    {
        if (Math.Abs(field.Value - value.Value) < 0.1)
            return;

        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    private void Gp32Path_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
        => Vm.NavigateGp32Command.Execute(null);

    private void PcList_ItemClick(object sender, ItemClickEventArgs e)
    {
        Vm.ActivePane = FilePane.Pc;
        if (e.ClickedItem is FileDisplayItem item)
            Vm.SelectedPcFile = item;
    }

    private void PcList_GotFocus(object sender, RoutedEventArgs e) => Vm.ActivePane = FilePane.Pc;

    private void PcList_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
        => Vm.PcFilesOpenCommand.Execute(null);

    private void Gp32List_ItemClick(object sender, ItemClickEventArgs e)
    {
        Vm.ActivePane = FilePane.Gp32;
        if (e.ClickedItem is FileDisplayItem item)
            Vm.SelectedGp32File = item;
    }

    private void Gp32List_GotFocus(object sender, RoutedEventArgs e) => Vm.ActivePane = FilePane.Gp32;

    private void Gp32List_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
        => Vm.Gp32FilesOpenCommand.Execute(null);

    private void PcList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => Vm.SelectedPcCount = PcList.SelectedItems.Count;

    private void Gp32List_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => Vm.SelectedGp32Count = Gp32List.SelectedItems.Count;

    private void CtxOpen_Click(object sender, RoutedEventArgs e)
    {
        if (Gp32List.FocusState != FocusState.Unfocused) Vm.Gp32FilesOpenCommand.Execute(null);
        else Vm.PcFilesOpenCommand.Execute(null);
    }

    private async void CtxDeletePc_Click(object sender, RoutedEventArgs e)
    {
        if (Vm.SelectedPcFile is null) return;
        var item = Vm.SelectedPcFile;
        var dialog = new ContentDialog
        {
            Title = "Conferma eliminazione",
            Content = $"Eliminare '{item.Name}' dal PC?",
            PrimaryButtonText = "Elimina",
            CloseButtonText = "Annulla",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = Content.XamlRoot
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        try
        {
            if (item.IsDirectory) Directory.Delete(item.FullPath, true);
            else File.Delete(item.FullPath);
            Vm.NavigatePcCommand.Execute(null);
            Vm.StatusMessage = $"{item.Name} eliminato dal PC.";
        }
        catch (Exception ex) { Vm.StatusMessage = ex.Message; }
    }

    private void Exit_Click(object sender, RoutedEventArgs e) => App.MainWindowRef?.Close();

    private async void Options_Click(object sender, RoutedEventArgs e)
    {
        var loc = Services.LocalizedStrings.Instance;

        var combo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, SelectedIndex = 0 };
        combo.Items.Add(loc["Opt_System"]);
        combo.Items.Add(loc["Opt_Italian"]);
        combo.Items.Add(loc["Opt_English"]);
        combo.SelectedIndex = loc.Language switch
        {
            "it" => 1,
            "en" => 2,
            _ => 0,
        };

        var panel = new StackPanel { Spacing = 12, MinWidth = 300 };
        panel.Children.Add(new TextBlock { Text = loc["Opt_Language"] });
        panel.Children.Add(combo);

        var dialog = new ContentDialog
        {
            Title = loc["Opt_Title"],
            Content = panel,
            PrimaryButtonText = loc["Opt_Save"],
            CloseButtonText = loc["Opt_Cancel"],
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = Content.XamlRoot
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
            return;

        loc.Language = combo.SelectedIndex switch
        {
            1 => "it",
            2 => "en",
            _ => "system",
        };
    }

    private async void About_Click(object sender, RoutedEventArgs e)
    {
        var loc = Services.LocalizedStrings.Instance;
        var dialog = new ContentDialog
        {
            Title = "GP32 Link Studio",
            Content = loc["Dlg_AboutBody"],
            CloseButtonText = loc["Dlg_Ok"],
            XamlRoot = Content.XamlRoot
        };
        await dialog.ShowAsync();
    }

    private sealed class ColumnSettings
    {
        public double PcNameWidth { get; set; }
        public double PcTypeWidth { get; set; }
        public double PcSizeWidth { get; set; }
        public double PcDateWidth { get; set; }
        public double GpNameWidth { get; set; }
        public double GpTypeWidth { get; set; }
        public double GpSizeWidth { get; set; }
        public double GpDateWidth { get; set; }
        public double LogPanelHeight { get; set; }
        public string? PcSortColumn { get; set; }
        public bool? PcSortAscending { get; set; }
        public string? GpSortColumn { get; set; }
        public bool? GpSortAscending { get; set; }
    }
}
