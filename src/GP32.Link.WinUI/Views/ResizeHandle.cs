using Microsoft.UI.Xaml;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Controls;

namespace GP32.Link.WinUI.Views;

public sealed class ResizeHandle : Grid
{
    public static readonly DependencyProperty CursorOrientationProperty =
        DependencyProperty.Register(
            nameof(CursorOrientation),
            typeof(Orientation),
            typeof(ResizeHandle),
            new PropertyMetadata(Orientation.Horizontal, OnCursorOrientationChanged));

    public Orientation CursorOrientation
    {
        get => (Orientation)GetValue(CursorOrientationProperty);
        set => SetValue(CursorOrientationProperty, value);
    }

    public ResizeHandle()
    {
        UpdateCursor();
    }

    private static void OnCursorOrientationChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ResizeHandle handle)
            handle.UpdateCursor();
    }

    private void UpdateCursor()
    {
        var shape = CursorOrientation == Orientation.Vertical
            ? InputSystemCursorShape.SizeNorthSouth
            : InputSystemCursorShape.SizeWestEast;
        ProtectedCursor = InputSystemCursor.Create(shape);
    }
}
