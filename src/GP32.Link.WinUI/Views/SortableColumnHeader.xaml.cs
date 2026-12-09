using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using GP32.Link.Core.Localization;
using GP32.Link.WinUI.Services;

namespace GP32.Link.WinUI.Views;

/// <summary>Sort state of one column header: none, or the direction currently applied.</summary>
public enum ColumnSortState
{
    None,
    Ascending,
    Descending,
}

/// <summary>
/// Column header cell for the file panels: click to sort, click again to invert,
/// with the up/down arrow on the active column, like the Explorer details view.
/// </summary>
public sealed partial class SortableColumnHeader : UserControl
{
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title), typeof(string), typeof(SortableColumnHeader), new PropertyMetadata(string.Empty, OnTitleChanged));

    public static readonly DependencyProperty SortStateProperty = DependencyProperty.Register(
        nameof(SortState), typeof(ColumnSortState), typeof(SortableColumnHeader), new PropertyMetadata(ColumnSortState.None, OnSortStateChanged));

    public event EventHandler? Invoked;

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public ColumnSortState SortState
    {
        get => (ColumnSortState)GetValue(SortStateProperty);
        set => SetValue(SortStateProperty, value);
    }

    public SortableColumnHeader()
    {
        InitializeComponent();
        UpdateAutomationName();
        Tapped += Header_Tapped;
        KeyDown += Header_KeyDown;
        PointerEntered += (_, _) => VisualStateManager.GoToState(this, "PointerOver", true);
        PointerExited += (_, _) => VisualStateManager.GoToState(this, "Normal", true);
        PointerCanceled += (_, _) => VisualStateManager.GoToState(this, "Normal", true);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new SortableColumnHeaderAutomationPeer(this);

    private static void OnTitleChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((SortableColumnHeader)sender).UpdateAutomationName();

    private static void OnSortStateChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((SortableColumnHeader)sender).UpdateAutomationName();

    private void UpdateAutomationName()
    {
        var name = SortState switch
        {
            ColumnSortState.Ascending => LocalizedStrings.Fmt(UiKeys.Acc_SortAscending, Title),
            ColumnSortState.Descending => LocalizedStrings.Fmt(UiKeys.Acc_SortDescending, Title),
            _ => Title,
        };
        AutomationProperties.SetName(this, name);
    }

    private void Header_Tapped(object sender, TappedRoutedEventArgs e)
    {
        RaiseInvoked();
        e.Handled = true;
    }

    private void Header_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is not (VirtualKey.Enter or VirtualKey.Space))
            return;

        RaiseInvoked();
        e.Handled = true;
    }

    private void RaiseInvoked() => Invoked?.Invoke(this, EventArgs.Empty);

    private sealed class SortableColumnHeaderAutomationPeer(SortableColumnHeader owner)
        : FrameworkElementAutomationPeer(owner), IInvokeProvider
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.HeaderItem;

        protected override object? GetPatternCore(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.Invoke ? this : base.GetPatternCore(patternInterface);

        public void Invoke() => owner.RaiseInvoked();
    }

    // Segoe MDL2 chevrons: E70E up, E70D down (the small arrows Explorer shows).
    internal string ArrowGlyphFor(ColumnSortState state) => state switch
    {
        ColumnSortState.Ascending => "\uE70E",
        ColumnSortState.Descending => "\uE70D",
        _ => "\u200B",
    };

    internal Visibility ArrowVisibilityFor(ColumnSortState state) =>
        state == ColumnSortState.None ? Visibility.Collapsed : Visibility.Visible;
}
