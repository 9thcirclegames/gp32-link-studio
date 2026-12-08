using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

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
        nameof(Title), typeof(string), typeof(SortableColumnHeader), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty SortStateProperty = DependencyProperty.Register(
        nameof(SortState), typeof(ColumnSortState), typeof(SortableColumnHeader), new PropertyMetadata(ColumnSortState.None));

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
        PointerEntered += (_, _) => VisualStateManager.GoToState(this, "PointerOver", true);
        PointerExited += (_, _) => VisualStateManager.GoToState(this, "Normal", true);
        PointerCanceled += (_, _) => VisualStateManager.GoToState(this, "Normal", true);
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
