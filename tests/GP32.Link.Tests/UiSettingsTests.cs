using GP32.Link.Core.Settings;
using Xunit;

namespace GP32.Link.Tests;

public sealed class UiSettingsTests
{
    [Fact]
    public void Load_ReadsTheExistingClrPropertyNames()
    {
        using var temp = new TempDir();
        var path = Write(temp, """
            {"PcNameWidth":240,"PcTypeWidth":100,"PcSizeWidth":101.5,"PcDateWidth":140,
             "GpNameWidth":241,"GpTypeWidth":102,"GpSizeWidth":103,"LogPanelHeight":150,
             "PcSortColumn":"Date","PcSortAscending":false,"GpSortColumn":"Size","GpSortAscending":true}
            """);

        var settings = SettingsFile.Load(path);

        Assert.Equal(240, settings.PcNameWidth);
        Assert.Equal(100, settings.PcTypeWidth);
        Assert.Equal(101.5, settings.PcSizeWidth);
        Assert.Equal(140, settings.PcDateWidth);
        Assert.Equal(241, settings.GpNameWidth);
        Assert.Equal(102, settings.GpTypeWidth);
        Assert.Equal(103, settings.GpSizeWidth);
        Assert.Equal(150, settings.LogPanelHeight);
        Assert.Equal("Date", settings.PcSortColumn);
        Assert.False(settings.PcSortAscending);
        Assert.Equal("Size", settings.GpSortColumn);
        Assert.True(settings.GpSortAscending);

        var roundTripPath = Path.Combine(temp.Root, "round-trip.json");
        Assert.True(SettingsFile.Save(roundTripPath, settings));
        var roundTripped = SettingsFile.Load(roundTripPath);
        Assert.Equal(240, roundTripped.PcNameWidth);
        Assert.Equal(103, roundTripped.GpSizeWidth);
        Assert.Equal("Date", roundTripped.PcSortColumn);
        Assert.False(roundTripped.PcSortAscending);
        Assert.Equal("Size", roundTripped.GpSortColumn);
        Assert.True(roundTripped.GpSortAscending);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("garbage")]
    [InlineData("[]")]
    [InlineData("\"settings\"")]
    [InlineData("null")]
    public void Load_InvalidDocument_ReturnsDefaults(string? content)
    {
        using var temp = new TempDir();
        var path = content is null ? Path.Combine(temp.Root, "missing.json") : Write(temp, content);

        AssertDefaults(SettingsFile.Load(path));
    }

    [Fact]
    public void Load_WrongFieldTypeDoesNotDiscardOtherFields()
    {
        using var temp = new TempDir();
        var path = Write(temp, "{\"PcNameWidth\":\"wide\",\"PcTypeWidth\":111,\"PcSortColumn\":42}");

        var settings = SettingsFile.Load(path);

        Assert.Null(settings.PcNameWidth);
        Assert.Equal(111, settings.PcTypeWidth);
        Assert.Null(settings.PcSortColumn);
    }

    [Fact]
    public void Load_ClampsPositiveWidthsToColumnLimits()
    {
        using var temp = new TempDir();
        var path = Write(temp, $"{{\"PcNameWidth\":{ColumnLimits.MinNameWidth / 2},\"PcTypeWidth\":{ColumnLimits.MaxTypeWidth * 2}}}");

        var settings = SettingsFile.Load(path);

        Assert.Equal(ColumnLimits.MinNameWidth, settings.PcNameWidth);
        Assert.Equal(ColumnLimits.MaxTypeWidth, settings.PcTypeWidth);
    }

    [Fact]
    public void Load_NonPositiveAndUnrepresentableNumbersUseDefaults()
    {
        using var temp = new TempDir();
        var path = Write(temp, "{\"PcNameWidth\":0,\"PcTypeWidth\":-1,\"PcSizeWidth\":1e999,\"PcDateWidth\":\"NaN\"}");

        var settings = SettingsFile.Load(path);

        Assert.Null(settings.PcNameWidth);
        Assert.Null(settings.PcTypeWidth);
        Assert.Null(settings.PcSizeWidth);
        Assert.Null(settings.PcDateWidth);
    }

    [Fact]
    public void Load_AcceptsMissingAndFutureVersionNumbers()
    {
        using var temp = new TempDir();
        var missing = SettingsFile.Load(Write(temp, "{\"PcNameWidth\":240}"));
        var future = SettingsFile.Load(Write(temp, "{\"Version\":999,\"PcNameWidth\":240}"));

        Assert.Equal(240, missing.PcNameWidth);
        Assert.Equal(240, future.PcNameWidth);
    }

    [Fact]
    public void Load_MissingWindowFieldsLeavesNoPlacement()
    {
        using var temp = new TempDir();
        var settings = SettingsFile.Load(Write(temp, "{\"PcNameWidth\":240}"));

        Assert.Null(WindowPlacementPolicy.FromSettings(settings));
    }

    [Fact]
    public void ToSettings_CopiesWindowPlacementFields()
    {
        var settings = new UiSettings();

        WindowPlacementPolicy.ToSettings(new WindowPlacement(-100, 25, 900, 600, true), settings);

        Assert.Equal(-100, settings.WindowX);
        Assert.Equal(25, settings.WindowY);
        Assert.Equal(900, settings.WindowWidth);
        Assert.Equal(600, settings.WindowHeight);
        Assert.True(settings.WindowMaximized);
    }

    [Fact]
    public void SaveAndLoad_RoundTripsWindowPlacementFields()
    {
        using var temp = new TempDir();
        var path = Path.Combine(temp.Root, "window-settings.json");
        var settings = new UiSettings
        {
            WindowX = -1800,
            WindowY = 42,
            WindowWidth = 1100.5,
            WindowHeight = 650,
            WindowMaximized = true
        };

        Assert.True(SettingsFile.Save(path, settings));

        var loaded = SettingsFile.Load(path);
        Assert.Equal(-1800, loaded.WindowX);
        Assert.Equal(42, loaded.WindowY);
        Assert.Equal(1100.5, loaded.WindowWidth);
        Assert.Equal(650, loaded.WindowHeight);
        Assert.True(loaded.WindowMaximized);
        Assert.Equal(new WindowPlacement(-1800, 42, 1100.5, 650, true), WindowPlacementPolicy.FromSettings(loaded));
    }

    [Theory]
    [InlineData("WindowX", "\"10\"")]
    [InlineData("WindowX", "2147483648")]
    [InlineData("WindowX", "-2147483649")]
    [InlineData("WindowX", "100001")]
    [InlineData("WindowY", "1.5")]
    [InlineData("WindowY", "-100001")]
    [InlineData("WindowWidth", "\"NaN\"")]
    [InlineData("WindowWidth", "1e999")]
    [InlineData("WindowWidth", "-1")]
    [InlineData("WindowHeight", "[]")]
    [InlineData("WindowHeight", "-1")]
    [InlineData("WindowMaximized", "1")]
    public void Load_InvalidWindowPlacementValuesBecomeNull(string name, string jsonValue)
    {
        using var temp = new TempDir();
        var settings = SettingsFile.Load(Write(temp, $"{{\"{name}\":{jsonValue}}}"));
        object? value = name switch
        {
            nameof(UiSettings.WindowX) => settings.WindowX,
            nameof(UiSettings.WindowY) => settings.WindowY,
            nameof(UiSettings.WindowWidth) => settings.WindowWidth,
            nameof(UiSettings.WindowHeight) => settings.WindowHeight,
            nameof(UiSettings.WindowMaximized) => settings.WindowMaximized,
            _ => throw new ArgumentOutOfRangeException(nameof(name))
        };

        Assert.Null(value);
    }

    [Fact]
    public void Load_ClampsWindowDimensionsToWindowLimits()
    {
        using var temp = new TempDir();
        var path = Write(temp, $"{{\"WindowWidth\":{WindowLimits.MinWidthDip / 2},\"WindowHeight\":{WindowLimits.MaxDip * 2}}}");

        var settings = SettingsFile.Load(path);

        Assert.Equal(WindowLimits.MinWidthDip, settings.WindowWidth);
        Assert.Equal(WindowLimits.MaxDip, settings.WindowHeight);
    }

    [Fact]
    public void Load_FutureVersionStillLoadsWindowPlacement()
    {
        using var temp = new TempDir();
        var path = Write(temp, "{\"Version\":999,\"WindowX\":12,\"WindowY\":34,\"WindowWidth\":800,\"WindowHeight\":500}");

        var settings = SettingsFile.Load(path);

        Assert.Equal(999, settings.Version);
        Assert.Equal(new WindowPlacement(12, 34, 800, 500, false), WindowPlacementPolicy.FromSettings(settings));
    }

    [Fact]
    public void SaveAndLoad_RoundTripAndWritesVersion()
    {
        using var temp = new TempDir();
        var path = Path.Combine(temp.Root, "settings.json");
        var settings = new UiSettings { PcNameWidth = 300, PcSortColumn = "Name", GpSortAscending = false, Version = 99 };

        Assert.True(SettingsFile.Save(path, settings));

        var json = File.ReadAllText(path);
        Assert.Contains("\"Version\":1", json);
        var loaded = SettingsFile.Load(path);
        Assert.Equal(300, loaded.PcNameWidth);
        Assert.Equal("Name", loaded.PcSortColumn);
        Assert.False(loaded.GpSortAscending);
        Assert.Equal(1, loaded.Version);
    }

    [Fact]
    public void Load_UnknownSortColumnBecomesNull()
    {
        using var temp = new TempDir();
        var settings = SettingsFile.Load(Write(temp, "{\"PcSortColumn\":\"Unknown\",\"GpSortColumn\":\"DateTime\"}"));

        Assert.Null(settings.PcSortColumn);
        Assert.Null(settings.GpSortColumn);
    }

    [Fact]
    public void Save_FailureReturnsFalseAndLeavesExistingDataIntact()
    {
        using var temp = new TempDir();
        var path = Path.Combine(temp.Root, "ui-columns.json");
        File.WriteAllText(path, "keep this data");

        Assert.False(SettingsFile.Save(path, new UiSettings { PcNameWidth = double.NaN }));
        Assert.Equal("keep this data", File.ReadAllText(path));
    }

    [Fact]
    public void Load_OversizedFileReturnsDefaults()
    {
        using var temp = new TempDir();
        var path = Write(temp, new string(' ', 64 * 1024 + 1));

        AssertDefaults(SettingsFile.Load(path));
    }

    private static string Write(TempDir temp, string content)
    {
        var path = Path.Combine(temp.Root, $"settings-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, content);
        return path;
    }

    private static void AssertDefaults(UiSettings settings)
    {
        Assert.Null(settings.PcNameWidth);
        Assert.Null(settings.PcTypeWidth);
        Assert.Null(settings.PcSizeWidth);
        Assert.Null(settings.PcDateWidth);
        Assert.Null(settings.GpNameWidth);
        Assert.Null(settings.GpTypeWidth);
        Assert.Null(settings.GpSizeWidth);
        Assert.Null(settings.LogPanelHeight);
        Assert.Null(settings.PcSortColumn);
        Assert.Null(settings.PcSortAscending);
        Assert.Null(settings.GpSortColumn);
        Assert.Null(settings.GpSortAscending);
        Assert.Null(settings.WindowX);
        Assert.Null(settings.WindowY);
        Assert.Null(settings.WindowWidth);
        Assert.Null(settings.WindowHeight);
        Assert.Null(settings.WindowMaximized);
    }
}
