using System.Globalization;
using GP32.Link.Core;
using GP32.Link.Core.Localization;
using Xunit;

namespace GP32.Link.Tests;

public class UiFormatTests
{
    [Theory]
    [InlineData(0, "0 B", "0 B")]
    [InlineData(1023, "1023 B", "1023 B")]
    [InlineData(1024, "1,0 KiB", "1.0 KiB")]
    [InlineData(1536, "1,5 KiB", "1.5 KiB")]
    [InlineData(1048576, "1,0 MiB", "1.0 MiB")]
    public void Size_UsesTheLanguageDecimalSeparator(long bytes, string italian, string english)
    {
        Assert.Equal(italian, UiFormat.Size(bytes, CultureInfo.GetCultureInfo("it-IT")));
        Assert.Equal(english, UiFormat.Size(bytes, CultureInfo.GetCultureInfo("en-US")));
    }

    [Fact]
    public void FileDate_UsesStableLanguageSpecificPatterns()
    {
        var time = new DateTime(2026, 12, 9, 14, 5, 0);

        Assert.Equal("09/12/2026 14:05", UiFormat.FileDate(time, CultureInfo.GetCultureInfo("it-IT")));
        Assert.Equal("2026-12-09 14:05", UiFormat.FileDate(time, CultureInfo.GetCultureInfo("en-US")));
    }

    [Fact]
    public void LanguageCultureMapsTheSupportedUiLanguages()
    {
        Assert.Equal("it-IT", UiFormat.LanguageCulture("it").Name);
        Assert.Equal("en-US", UiFormat.LanguageCulture("en").Name);
    }

    [Fact]
    public void ByteUnitsExposeBinaryUnitSizes()
    {
        Assert.Equal(1024L, ByteUnits.KiB);
        Assert.Equal(1024L * 1024, ByteUnits.MiB);
    }
}
