namespace GP32.Link.Core.Settings;

public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public int Right => (int)Math.Clamp((long)X + Width, int.MinValue, int.MaxValue);
    public int Bottom => (int)Math.Clamp((long)Y + Height, int.MinValue, int.MaxValue);
}

public sealed record WindowPlacement(int X, int Y, double WidthDip, double HeightDip, bool Maximized);

public static class WindowLimits
{
    public const double DefaultWidthDip = 1100;
    public const double DefaultHeightDip = 650;
    public const double MinWidthDip = 720;
    public const double MinHeightDip = 480;
    public const double MaxDip = 16384;
    public const int MinVisibleWidth = 100;
    public const int MinVisibleHeight = 50;
}

public static class WindowPlacementPolicy
{
    public static WindowPlacement? FromSettings(UiSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.WindowX is not { } x
            || settings.WindowY is not { } y
            || settings.WindowWidth is not { } width
            || settings.WindowHeight is not { } height)
            return null;

        return new WindowPlacement(x, y, width, height, settings.WindowMaximized ?? false);
    }

    public static void ToSettings(WindowPlacement placement, UiSettings into)
    {
        ArgumentNullException.ThrowIfNull(placement);
        ArgumentNullException.ThrowIfNull(into);
        into.WindowX = placement.X;
        into.WindowY = placement.Y;
        into.WindowWidth = placement.WidthDip;
        into.WindowHeight = placement.HeightDip;
        into.WindowMaximized = placement.Maximized;
    }

    public static (PixelRect Bounds, bool Maximized) Resolve(
        WindowPlacement? saved,
        double scale,
        PixelRect current,
        IReadOnlyList<PixelRect> workAreas)
    {
        ArgumentNullException.ThrowIfNull(workAreas);
        if (!double.IsFinite(scale) || scale <= 0 || scale > 8)
            scale = 1;

        var maximized = saved?.Maximized ?? false;
        if (workAreas.Count == 0)
        {
            return (new PixelRect(
                current.X,
                current.Y,
                ScaleToPixels(WindowLimits.DefaultWidthDip, scale),
                ScaleToPixels(WindowLimits.DefaultHeightDip, scale)), maximized);
        }

        var bestOverlapArea = saved is null ? -1 : FindBestOverlapArea(saved, scale, workAreas);
        var hasVisibleOverlap = saved is not null && HasMinimumVisibleOverlap(saved, scale, workAreas[bestOverlapArea]);
        var areaIndex = hasVisibleOverlap
            ? bestOverlapArea
            : FindAreaContaining(current.X, current.Y, workAreas);
        var area = workAreas[areaIndex];

        var widthDip = saved?.WidthDip ?? WindowLimits.DefaultWidthDip;
        var heightDip = saved?.HeightDip ?? WindowLimits.DefaultHeightDip;
        var width = ClampDimension(widthDip, WindowLimits.DefaultWidthDip, WindowLimits.MinWidthDip, scale, area.Width);
        var height = ClampDimension(heightDip, WindowLimits.DefaultHeightDip, WindowLimits.MinHeightDip, scale, area.Height);

        var x = hasVisibleOverlap
            ? ClampPosition(saved!.X, area.X, area.Width, width)
            : CenterPosition(area.X, area.Width, width);
        var y = hasVisibleOverlap
            ? ClampPosition(saved!.Y, area.Y, area.Height, height)
            : CenterPosition(area.Y, area.Height, height);

        return (new PixelRect(x, y, width, height), maximized);
    }

    private static int FindBestOverlapArea(WindowPlacement saved, double scale, IReadOnlyList<PixelRect> workAreas)
    {
        var width = ScaleToPixels(ValidDipOr(saved.WidthDip, WindowLimits.DefaultWidthDip), scale);
        var height = ScaleToPixels(ValidDipOr(saved.HeightDip, WindowLimits.DefaultHeightDip), scale);
        var bestArea = 0;
        long bestIntersection = -1;

        for (var i = 0; i < workAreas.Count; i++)
        {
            var intersection = Intersection(saved.X, saved.Y, width, height, workAreas[i]);
            var area = (long)intersection.Width * intersection.Height;
            if (area > bestIntersection)
            {
                bestIntersection = area;
                bestArea = i;
            }
        }

        return bestArea;
    }

    private static bool HasMinimumVisibleOverlap(WindowPlacement saved, double scale, PixelRect area)
    {
        var width = ScaleToPixels(ValidDipOr(saved.WidthDip, WindowLimits.DefaultWidthDip), scale);
        var height = ScaleToPixels(ValidDipOr(saved.HeightDip, WindowLimits.DefaultHeightDip), scale);
        var intersection = Intersection(saved.X, saved.Y, width, height, area);
        return intersection.Width >= WindowLimits.MinVisibleWidth
            && intersection.Height >= WindowLimits.MinVisibleHeight;
    }

    private static (int Width, int Height) Intersection(int x, int y, int width, int height, PixelRect area)
    {
        var right = (long)x + width;
        var bottom = (long)y + height;
        var areaRight = (long)area.X + Math.Max(0, area.Width);
        var areaBottom = (long)area.Y + Math.Max(0, area.Height);
        var intersectionWidth = Math.Max(0, Math.Min(right, areaRight) - Math.Max((long)x, area.X));
        var intersectionHeight = Math.Max(0, Math.Min(bottom, areaBottom) - Math.Max((long)y, area.Y));
        return ((int)intersectionWidth, (int)intersectionHeight);
    }

    private static int FindAreaContaining(int x, int y, IReadOnlyList<PixelRect> workAreas)
    {
        for (var i = 0; i < workAreas.Count; i++)
        {
            var area = workAreas[i];
            if (x >= area.X && (long)x < (long)area.X + Math.Max(0, area.Width)
                && y >= area.Y && (long)y < (long)area.Y + Math.Max(0, area.Height))
                return i;
        }

        return 0;
    }

    private static int ClampDimension(double requestedDip, double defaultDip, double minimumDip, double scale, int areaSize)
    {
        var maximumPixels = Math.Max(0, areaSize);
        var minimumPixels = Math.Min(ScaleToPixels(minimumDip, scale), maximumPixels);
        var requestedPixels = ScaleToPixels(ValidDipOr(requestedDip, defaultDip), scale);
        return Math.Clamp(requestedPixels, minimumPixels, maximumPixels);
    }

    private static int ScaleToPixels(double dip, double scale)
    {
        var pixels = Math.Round(dip * scale, MidpointRounding.AwayFromZero);
        if (pixels >= int.MaxValue)
            return int.MaxValue;
        if (pixels <= 0)
            return 0;
        return (int)pixels;
    }

    private static double ValidDipOr(double dip, double fallback) =>
        double.IsFinite(dip) && dip > 0 ? dip : fallback;

    private static int ClampPosition(int requested, int areaStart, int areaSize, int windowSize)
    {
        var lower = (long)areaStart;
        var upper = (long)areaStart + Math.Max(0, areaSize) - windowSize;
        if (upper < lower)
            upper = lower;
        return SaturateToInt(Math.Clamp((long)requested, lower, upper));
    }

    private static int CenterPosition(int areaStart, int areaSize, int windowSize)
    {
        var offset = (Math.Max(0, areaSize) - windowSize) / 2;
        return SaturateToInt((long)areaStart + offset);
    }

    private static int SaturateToInt(long value) => (int)Math.Clamp(value, int.MinValue, int.MaxValue);
}
