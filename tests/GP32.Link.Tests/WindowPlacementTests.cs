using GP32.Link.Core.Settings;
using Xunit;

namespace GP32.Link.Tests;

public sealed class WindowPlacementTests
{
    private static readonly PixelRect StandardArea = new(0, 0, 1920, 1080);

    [Theory]
    [InlineData(1, 1920, 1080, 1100, 650)]
    [InlineData(1.5, 1920, 1080, 1650, 975)]
    [InlineData(2, 1920, 1040, 1920, 1040)]
    public void Resolve_DefaultPlacementScalesAndClampsSize(
        double scale,
        int areaWidth,
        int areaHeight,
        int expectedWidth,
        int expectedHeight)
    {
        var area = new PixelRect(0, 0, areaWidth, areaHeight);

        var (bounds, maximized) = WindowPlacementPolicy.Resolve(null, scale, new PixelRect(100, 100, 400, 300), [area]);

        Assert.Equal(expectedWidth, bounds.Width);
        Assert.Equal(expectedHeight, bounds.Height);
        Assert.Equal((areaWidth - expectedWidth) / 2, bounds.X);
        Assert.Equal((areaHeight - expectedHeight) / 2, bounds.Y);
        Assert.False(maximized);
    }

    [Fact]
    public void Resolve_KeepsSavedPlacementOnSecondMonitorWithNegativeX()
    {
        PixelRect[] areas = [new(-1920, 0, 1920, 1080), StandardArea];
        var saved = new WindowPlacement(-1500, 100, 1000, 700, false);

        var (bounds, _) = WindowPlacementPolicy.Resolve(saved, 1, new PixelRect(100, 100, 800, 600), areas);

        Assert.Equal(new PixelRect(-1500, 100, 1000, 700), bounds);
    }

    [Fact]
    public void Resolve_DisconnectedPlacementCentersInAreaContainingCurrentWindow()
    {
        var saved = new WindowPlacement(5000, 100, 1000, 700, false);

        var (bounds, _) = WindowPlacementPolicy.Resolve(saved, 1, new PixelRect(100, 100, 800, 600), [StandardArea]);

        Assert.Equal(new PixelRect(460, 190, 1000, 700), bounds);
    }

    [Fact]
    public void Resolve_ShiftsPartlyOffBottomRightWindowInsideArea()
    {
        var saved = new WindowPlacement(1500, 800, 800, 600, false);

        var (bounds, _) = WindowPlacementPolicy.Resolve(saved, 1, new PixelRect(100, 100, 800, 600), [StandardArea]);

        Assert.Equal(new PixelRect(1120, 480, 800, 600), bounds);
    }

    [Fact]
    public void Resolve_RaisesSizeBelowMinimum()
    {
        var saved = new WindowPlacement(100, 100, 200, 200, false);

        var (bounds, _) = WindowPlacementPolicy.Resolve(saved, 1, new PixelRect(100, 100, 800, 600), [StandardArea]);

        Assert.Equal(720, bounds.Width);
        Assert.Equal(480, bounds.Height);
    }

    [Fact]
    public void Resolve_ClampsSizeAboveArea()
    {
        var area = new PixelRect(0, 0, 1280, 720);
        var saved = new WindowPlacement(100, 100, 2000, 1500, false);

        var (bounds, _) = WindowPlacementPolicy.Resolve(saved, 1, new PixelRect(100, 100, 800, 600), [area]);

        Assert.Equal(new PixelRect(0, 0, 1280, 720), bounds);
    }

    [Fact]
    public void Resolve_SelectsAreaWithLargestSavedIntersection()
    {
        PixelRect[] areas = [new(0, 0, 1000, 800), new(1000, 0, 1000, 800)];
        var saved = new WindowPlacement(800, 100, 800, 500, false);

        var (bounds, _) = WindowPlacementPolicy.Resolve(saved, 1, new PixelRect(100, 100, 500, 500), areas);

        Assert.Equal(new PixelRect(1000, 100, 800, 500), bounds);
    }

    [Fact]
    public void Resolve_EmptyWorkAreasUsesCurrentPositionWithoutThrowing()
    {
        var (bounds, maximized) = WindowPlacementPolicy.Resolve(null, 1, new PixelRect(-50, 80, 600, 400), []);

        Assert.Equal(new PixelRect(-50, 80, 1100, 650), bounds);
        Assert.False(maximized);
    }

    [Theory]
    [MemberData(nameof(InvalidScales))]
    public void Resolve_InvalidScaleUsesOne(double scale)
    {
        var (bounds, _) = WindowPlacementPolicy.Resolve(null, scale, new PixelRect(100, 100, 400, 300), [StandardArea]);

        Assert.Equal(1100, bounds.Width);
        Assert.Equal(650, bounds.Height);
    }

    public static IEnumerable<object[]> InvalidScales =>
    [
        [double.NaN],
        [0d],
        [-1d],
        [100d]
    ];

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void Resolve_PassesSavedMaximizedState(bool savedMaximized, bool expected)
    {
        var saved = new WindowPlacement(100, 100, 900, 600, savedMaximized);

        var (_, maximized) = WindowPlacementPolicy.Resolve(saved, 1, new PixelRect(100, 100, 800, 600), [StandardArea]);

        Assert.Equal(expected, maximized);
    }

    [Fact]
    public void Resolve_NoSavedPlacementIsNotMaximized()
    {
        var (_, maximized) = WindowPlacementPolicy.Resolve(null, 1, new PixelRect(100, 100, 800, 600), [StandardArea]);

        Assert.False(maximized);
    }

    [Fact]
    public void Resolve_FixedSeedRandomPlacementsStayValidInsideAWorkArea()
    {
        const int seed = 0x632;
        var random = new Random(seed);
        for (var i = 0; i < 500; i++)
        {
            var areas = Enumerable.Range(0, random.Next(1, 5))
                .Select(_ => new PixelRect(random.Next(-10000, 10000), random.Next(-10000, 10000), random.Next(100, 4001), random.Next(100, 4001)))
                .ToArray();
            var current = new PixelRect(random.Next(-15000, 15000), random.Next(-15000, 15000), random.Next(1, 2000), random.Next(1, 1200));
            var saved = random.Next(2) == 0
                ? null
                : new WindowPlacement(random.Next(-15000, 15000), random.Next(-15000, 15000), random.Next(100, 4001), random.Next(100, 4001), random.Next(2) == 0);
            var scale = random.Next(50, 301) / 100d;

            var (bounds, _) = WindowPlacementPolicy.Resolve(saved, scale, current, areas);
            var context = $"seed={seed}; case={i}; saved={saved}; scale={scale}; current={current}; " +
                $"bounds={bounds}; workAreas=[{string.Join(", ", areas)}].";

            var containingAreas = areas.Where(area =>
                bounds.X >= area.X
                && bounds.Y >= area.Y
                && bounds.Right <= area.Right
                && bounds.Bottom <= area.Bottom).ToArray();
            Assert.True(containingAreas.Length > 0, $"No work area contains the resolved bounds. {context}");
            var minWidth = (int)Math.Round(WindowLimits.MinWidthDip * scale);
            var minHeight = (int)Math.Round(WindowLimits.MinHeightDip * scale);
            Assert.True(containingAreas.Any(area =>
                (area.Width < minWidth ? bounds.Width == area.Width : bounds.Width >= minWidth)
                && (area.Height < minHeight ? bounds.Height == area.Height : bounds.Height >= minHeight)),
                $"Resolved bounds do not respect the minimum size within the selected work area. {context}");
        }
    }

    [Fact]
    public void PixelRect_RightAndBottomAreExclusiveEdges()
    {
        var rect = new PixelRect(-10, 15, 100, 50);

        Assert.Equal(90, rect.Right);
        Assert.Equal(65, rect.Bottom);
    }
}
