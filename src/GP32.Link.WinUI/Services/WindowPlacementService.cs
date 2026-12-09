using System.Runtime.InteropServices;
using GP32.Link.Core.Settings;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;
using WinRT.Interop;

namespace GP32.Link.WinUI.Services;

internal static class WindowPlacementService
{
    public static void Apply(Window window, WindowPlacement? saved)
    {
        try
        {
            var scale = GetScale(window);
            var currentPosition = window.AppWindow.Position;
            var currentSize = window.AppWindow.Size;
            var current = new PixelRect(currentPosition.X, currentPosition.Y, currentSize.Width, currentSize.Height);
            var primary = DisplayArea.Primary;
            var workAreas = DisplayArea.FindAll()
                .OrderByDescending(area => area == primary)
                .Select(area => area.WorkArea)
                .Select(area => new PixelRect(area.X, area.Y, area.Width, area.Height))
                .ToArray();
            var resolved = WindowPlacementPolicy.Resolve(saved, scale, current, workAreas);
            window.AppWindow.MoveAndResize(new RectInt32(
                resolved.Bounds.X, resolved.Bounds.Y, resolved.Bounds.Width, resolved.Bounds.Height));

            if (resolved.Maximized && window.AppWindow.Presenter is OverlappedPresenter presenter)
                presenter.Maximize();
        }
        catch
        {
        }
    }

    public static WindowPlacement? Capture(Window window, WindowPlacement? previous)
    {
        try
        {
            if (window.AppWindow.Presenter is not OverlappedPresenter presenter)
                return previous;

            if (presenter.State == OverlappedPresenterState.Maximized)
                return previous is null ? null : previous with { Maximized = true };
            if (presenter.State == OverlappedPresenterState.Minimized)
                return previous;
            if (presenter.State != OverlappedPresenterState.Restored)
                return previous;

            var scale = GetScale(window);
            var position = window.AppWindow.Position;
            var size = window.AppWindow.Size;
            return new WindowPlacement(position.X, position.Y, size.Width / scale, size.Height / scale, Maximized: false);
        }
        catch
        {
            return previous;
        }
    }

    private static double GetScale(Window window)
    {
        var dpi = GetDpiForWindow(WindowNative.GetWindowHandle(window));
        return (dpi == 0 ? 96u : dpi) / 96.0;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);
}
