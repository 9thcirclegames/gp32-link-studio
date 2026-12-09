using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI.Core;
using GP32.Link.WinUI.ViewModels;
using System.Diagnostics;
using System.ComponentModel;
using System.Windows.Input;
using System.Runtime.CompilerServices;
using GP32.Link.Core;
using GP32.Link.Core.Localization;
using GP32.Link.Core.Settings;

namespace GP32.Link.WinUI.Views;

public sealed partial class MainWindow : Window, INotifyPropertyChanged
{
    private const double DefaultNameColumnWidth = 240;
    private const double DefaultTypeColumnWidth = 100;
    private const double DefaultSizeColumnWidth = 100;
    private const double DefaultDateColumnWidth = 140;
    private const double DefaultLogPanelHeight = 150;
    private GridLength _pcNameColumnWidth = new(DefaultNameColumnWidth);
    private GridLength _pcTypeColumnWidth = new(DefaultTypeColumnWidth);
    private GridLength _pcSizeColumnWidth = new(DefaultSizeColumnWidth);
    private GridLength _pcDateColumnWidth = new(DefaultDateColumnWidth);
    private GridLength _gpNameColumnWidth = new(DefaultNameColumnWidth);
    private GridLength _gpTypeColumnWidth = new(DefaultTypeColumnWidth);
    private GridLength _gpSizeColumnWidth = new(DefaultSizeColumnWidth);
    private GridLength _logPanelHeight = new(DefaultLogPanelHeight);

    public GridLength PcNameColumnWidth { get => _pcNameColumnWidth; set => SetColumnWidth(ref _pcNameColumnWidth, value); }
    public GridLength PcTypeColumnWidth { get => _pcTypeColumnWidth; set => SetColumnWidth(ref _pcTypeColumnWidth, value); }
    public GridLength PcSizeColumnWidth { get => _pcSizeColumnWidth; set => SetColumnWidth(ref _pcSizeColumnWidth, value); }
    public GridLength PcDateColumnWidth { get => _pcDateColumnWidth; set => SetColumnWidth(ref _pcDateColumnWidth, value); }
    public GridLength GpNameColumnWidth { get => _gpNameColumnWidth; set => SetColumnWidth(ref _gpNameColumnWidth, value); }
    public GridLength GpTypeColumnWidth { get => _gpTypeColumnWidth; set => SetColumnWidth(ref _gpTypeColumnWidth, value); }
    public GridLength GpSizeColumnWidth { get => _gpSizeColumnWidth; set => SetColumnWidth(ref _gpSizeColumnWidth, value); }
    public GridLength LogPanelHeight { get => _logPanelHeight; set => SetColumnWidth(ref _logPanelHeight, value); }

    private UiSettings _columnSettings = new();
    private WindowPlacement? _windowPlacement;
    private bool _settingsFileExists;
    private bool _settingsChanged;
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
        AppPaths.Default.EnsureCreated();
        LoadColumnSettings();
        InitializeComponent();
        WireSortHeaders();
        LoadSortSettings();
        SetupKeyboardAccelerators();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBorder);
        Root.Loaded += MainWindow_Loaded;
        Closed += MainWindow_Closed;
        AppWindow.Closing += (_, _) =>
        {
            _windowPlacement = Services.WindowPlacementService.Capture(this, _windowPlacement);
            _settingsChanged = true;
        };
    }

    internal void ApplyStartupPlacement()
    {
        _windowPlacement = WindowPlacementPolicy.FromSettings(_columnSettings);
        Services.WindowPlacementService.Apply(this, _windowPlacement);
        _windowPlacement = Services.WindowPlacementService.Capture(this, _windowPlacement);
    }

    private MainViewModel Vm => (MainViewModel)Root.DataContext;

    // Execute alone ignores CanExecute: a key or a double click must not start what the button has turned off.
    private static void Invoke(ICommand command)
    {
        if (command.CanExecute(null))
            command.Execute(null);
    }

    private void SetupKeyboardAccelerators()
    {
        (VirtualKey key, ICommand command)[] accels =
        {
            (VirtualKey.F2, Vm.ConnectCommand),
            (VirtualKey.F3, Vm.GetInfoCommand),
            (VirtualKey.F4, Vm.GetIdsCommand),
            (VirtualKey.F5, Vm.RefreshGp32Command),
            (VirtualKey.F6, Vm.UploadCommand),
            (VirtualKey.F7, Vm.DownloadCommand),
            (VirtualKey.F8, Vm.MkDirCommand),
            (VirtualKey.F9, Vm.RunFileCommand),
            (VirtualKey.F10, Vm.EndLinkCommand),
            (VirtualKey.F11, Vm.SyncCommand),
            (VirtualKey.Delete, Vm.DeleteCommand),
        };
        foreach (var (key, command) in accels)
        {
            var acc = new KeyboardAccelerator { Key = key, Modifiers = VirtualKeyModifiers.None };
            acc.Invoked += (s, e) =>
            {
                if (HasOpenPopup() || (key == VirtualKey.Delete && IsTextEditorFocused()))
                    return;

                Invoke(command);
                e.Handled = true;
            };
            Root.KeyboardAccelerators.Add(acc);
        }

        var details = new KeyboardAccelerator { Key = VirtualKey.Enter, Modifiers = VirtualKeyModifiers.Menu };
        details.Invoked += (s, e) =>
        {
            if (HasOpenPopup())
                return;

            if (Vm.ShowDetailsCommand.CanExecute(null))
                Vm.ShowDetailsCommand.Execute(null);
            e.Handled = true;
        };
        Root.KeyboardAccelerators.Add(details);
    }

    private bool HasOpenPopup() =>
        VisualTreeHelper.GetOpenPopupsForXamlRoot(Content.XamlRoot).Count > 0;

    private bool IsTextEditorFocused()
    {
        var current = FocusManager.GetFocusedElement(Content.XamlRoot) as DependencyObject;
        while (current is not null)
        {
            if (current is TextBox or AutoSuggestBox or PasswordBox or ComboBox or RichEditBox)
                return true;

            current = VisualTreeHelper.GetParent(current);
        }

        return false;
    }

    private void MainWindow_Closed(object sender, WindowEventArgs args)
    {
        Root.Loaded -= MainWindow_Loaded;
        DetachHeaderSyncEvents();
        if (_settingsFileExists || _settingsChanged)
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

    private void LoadColumnSettings()
    {
        _settingsFileExists = File.Exists(AppPaths.Default.UiColumnsFile);
        _columnSettings = SettingsFile.Load(AppPaths.Default.UiColumnsFile);

        if (_columnSettings.PcNameWidth is { } pcNameWidth) PcNameColumnWidth = new GridLength(pcNameWidth);
        if (_columnSettings.PcTypeWidth is { } pcTypeWidth) PcTypeColumnWidth = new GridLength(pcTypeWidth);
        if (_columnSettings.PcSizeWidth is { } pcSizeWidth) PcSizeColumnWidth = new GridLength(pcSizeWidth);
        if (_columnSettings.PcDateWidth is { } pcDateWidth) PcDateColumnWidth = new GridLength(pcDateWidth);
        if (_columnSettings.GpNameWidth is { } gpNameWidth) GpNameColumnWidth = new GridLength(gpNameWidth);
        if (_columnSettings.GpTypeWidth is { } gpTypeWidth) GpTypeColumnWidth = new GridLength(gpTypeWidth);
        if (_columnSettings.GpSizeWidth is { } gpSizeWidth) GpSizeColumnWidth = new GridLength(gpSizeWidth);
        if (_columnSettings.LogPanelHeight is { } logPanelHeight) LogPanelHeight = new GridLength(logPanelHeight);
    }

    private void SaveColumnSettings()
    {
        var settings = new UiSettings
        {
            PcNameWidth = PcNameColumnWidth.Value,
            PcTypeWidth = PcTypeColumnWidth.Value,
            PcSizeWidth = PcSizeColumnWidth.Value,
            PcDateWidth = PcDateColumnWidth.Value,
            GpNameWidth = GpNameColumnWidth.Value,
            GpTypeWidth = GpTypeColumnWidth.Value,
            GpSizeWidth = GpSizeColumnWidth.Value,
            LogPanelHeight = LogPanelHeight.Value,
            PcSortColumn = Vm.PcSortColumn.ToString(),
            PcSortAscending = Vm.PcSortAscending,
            GpSortColumn = Vm.GpSortColumn.ToString(),
            GpSortAscending = Vm.GpSortAscending
        };
        if (_windowPlacement is not null)
            WindowPlacementPolicy.ToSettings(_windowPlacement, settings);
        if (!SettingsFile.Save(AppPaths.Default.UiColumnsFile, settings))
        {
            Debug.WriteLine("Impossibile salvare ui-columns.json.");
        }
    }

    // The ViewModel is created by the XAML, so the sort settings can only be applied
    // after InitializeComponent: the lists are loaded asynchronously afterwards and
    // pick the sort up on their own.
    private void LoadSortSettings()
    {
        if (Enum.TryParse(_columnSettings.PcSortColumn, out ViewModels.FileSortColumn pcColumn)
            && Enum.IsDefined(pcColumn))
            Vm.PcSortColumn = pcColumn;
        if (_columnSettings.PcSortAscending is { } pcAscending)
            Vm.PcSortAscending = pcAscending;
        if (Enum.TryParse(_columnSettings.GpSortColumn, out ViewModels.FileSortColumn gpColumn)
            && Enum.IsDefined(gpColumn))
            Vm.GpSortColumn = gpColumn;
        if (_columnSettings.GpSortAscending is { } gpAscending)
            Vm.GpSortAscending = gpAscending;
    }

    private void WireSortHeaders()
    {
        foreach (var header in PcHeaderGrid.Children.OfType<SortableColumnHeader>())
            header.Invoked += PcHeader_Invoked;
        foreach (var header in GpHeaderGrid.Children.OfType<SortableColumnHeader>())
            header.Invoked += GpHeader_Invoked;
    }

    private void PcHeader_Invoked(object? sender, EventArgs e)
    {
        if (sender is SortableColumnHeader { Tag: string column })
        {
            Vm.SortPcCommand.Execute(column);
            _settingsChanged = true;
        }
    }

    private void GpHeader_Invoked(object? sender, EventArgs e)
    {
        if (sender is SortableColumnHeader { Tag: string column })
        {
            Vm.SortGpCommand.Execute(column);
            _settingsChanged = true;
        }
    }

    private void PcPath_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
        => Invoke(Vm.NavigatePcCommand);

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
        _settingsChanged = true;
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
        LogPanelHeight = ResizeSingle(LogPanelHeight, -delta, ColumnLimits.MinLogPanelHeight);
        _settingsChanged = true;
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
        => Invoke(Vm.NavigateGp32Command);

    private void PcList_ItemClick(object sender, ItemClickEventArgs e)
    {
        Vm.ActivePane = FilePane.Pc;
        if (e.ClickedItem is FileDisplayItem item && !IsExtendingSelection())
            Vm.SelectedPcFile = item;
    }

    // Assigning SelectedItem replaces the whole selection, so a Ctrl or Shift click must not do it.
    private static bool IsExtendingSelection() =>
        InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(CoreVirtualKeyStates.Down)
        || InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(CoreVirtualKeyStates.Down);

    private void PcList_GotFocus(object sender, RoutedEventArgs e) => Vm.ActivePane = FilePane.Pc;

    private void PcList_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
        => Invoke(Vm.PcFilesOpenCommand);

    private void Gp32List_ItemClick(object sender, ItemClickEventArgs e)
    {
        Vm.ActivePane = FilePane.Gp32;
        if (e.ClickedItem is FileDisplayItem item && !IsExtendingSelection())
            Vm.SelectedGp32File = item;
    }

    private void Gp32List_GotFocus(object sender, RoutedEventArgs e) => Vm.ActivePane = FilePane.Gp32;

    private void Gp32List_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
        => Invoke(Vm.Gp32FilesOpenCommand);

    private void PcList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        Vm.SelectedPcCount = PcList.SelectedItems.Count;
        Vm.SetSelection(FilePane.Pc, PcList.SelectedItems.OfType<FileDisplayItem>());
    }

    private void Gp32List_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        Vm.SelectedGp32Count = Gp32List.SelectedItems.Count;
        Vm.SetSelection(FilePane.Gp32, Gp32List.SelectedItems.OfType<FileDisplayItem>());
    }

    private void CtxOpen_Click(object sender, RoutedEventArgs e)
    {
        if (Gp32List.FocusState != FocusState.Unfocused) Invoke(Vm.Gp32FilesOpenCommand);
        else Invoke(Vm.PcFilesOpenCommand);
    }

    private async void CtxDeletePc_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (Vm.IsBatchRunning)
                return;

            var items = PcList.SelectedItems.OfType<FileDisplayItem>()
                .Where(item => !item.IsParentEntry)
                .ToArray();
            if (items.Length == 0)
                return;

            var loc = Services.LocalizedStrings.Instance;
            var dialog = new ContentDialog
            {
                Title = loc[UiKeys.Dlg_DeletePcTitle],
                Content = items.Length == 1
                    ? Services.LocalizedStrings.Fmt(UiKeys.Dlg_DeletePcBody, items[0].Name)
                    : Services.LocalizedStrings.Fmt(UiKeys.Dlg_DeletePcManyBody, items.Length),
                PrimaryButtonText = loc[UiKeys.Dlg_Delete],
                CloseButtonText = loc[UiKeys.Dlg_Cancel],
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = Content.XamlRoot
            };
            if (await Services.TransferDialogs.ShowAsync(dialog) != ContentDialogResult.Primary || Vm.IsBatchRunning)
                return;

            var succeeded = 0;
            var failed = 0;
            foreach (var item in items)
            {
                try
                {
                    Services.PcRecycleBin.Delete(item.FullPath, item.IsDirectory);
                    succeeded++;
                }
                catch (Exception)
                {
                    failed++;
                }
            }

            Invoke(Vm.NavigatePcCommand);
            Vm.StatusMessage = failed == 0
                ? items.Length == 1
                    ? Services.LocalizedStrings.Fmt(UiKeys.Msg_DeletedPc, items[0].Name)
                    : Services.LocalizedStrings.Fmt(UiKeys.Msg_DeletedPcMany, succeeded)
                : Services.LocalizedStrings.Fmt(UiKeys.Msg_DeletedPcPartial, succeeded, failed);
        }
        catch (Exception ex)
        {
            Vm.StatusMessage = Services.ErrorText.Status(ex);
            Vm.LogLocalized(UiKeys.Log_UiHandlerError, nameof(CtxDeletePc_Click), ex.Message);
        }
    }

    private void Exit_Click(object sender, RoutedEventArgs e) => App.MainWindowRef?.Close();

    private async void Options_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var loc = Services.LocalizedStrings.Instance;

            var combo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, SelectedIndex = 0 };
            combo.Items.Add(loc[UiKeys.Opt_System]);
            combo.Items.Add(loc[UiKeys.Opt_Italian]);
            combo.Items.Add(loc[UiKeys.Opt_English]);
            combo.SelectedIndex = loc.Language switch
            {
                "it" => 1,
                "en" => 2,
                _ => 0,
            };

            var panel = new StackPanel { Spacing = 12, MinWidth = 300 };
            panel.Children.Add(new TextBlock { Text = loc[UiKeys.Opt_Language] });
            panel.Children.Add(combo);

            var dialog = new ContentDialog
            {
                Title = loc[UiKeys.Opt_Title],
                Content = panel,
                PrimaryButtonText = loc[UiKeys.Opt_Save],
                CloseButtonText = loc[UiKeys.Opt_Cancel],
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = Content.XamlRoot
            };

            if (await Services.TransferDialogs.ShowAsync(dialog) != ContentDialogResult.Primary)
                return;

            loc.Language = combo.SelectedIndex switch
            {
                1 => "it",
                2 => "en",
                _ => "system",
            };
        }
        catch (Exception ex)
        {
            Vm.StatusMessage = Services.ErrorText.Status(ex);
            Vm.LogLocalized(UiKeys.Log_UiHandlerError, nameof(Options_Click), ex.Message);
        }
    }

    private async void About_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var loc = Services.LocalizedStrings.Instance;
            var dialog = new ContentDialog
            {
                Title = loc[UiKeys.App_Name],
                Content = loc[UiKeys.Dlg_AboutBody],
                CloseButtonText = loc[UiKeys.Dlg_Ok],
                XamlRoot = Content.XamlRoot
            };
            await Services.TransferDialogs.ShowAsync(dialog);
        }
        catch (Exception ex)
        {
            Vm.StatusMessage = Services.ErrorText.Status(ex);
            Vm.LogLocalized(UiKeys.Log_UiHandlerError, nameof(About_Click), ex.Message);
        }
    }

}
