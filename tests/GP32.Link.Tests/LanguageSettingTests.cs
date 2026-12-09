using GP32.Link.Core.Settings;
using Xunit;

namespace GP32.Link.Tests;

public sealed class LanguageSettingTests
{
    [Theory]
    [InlineData("system")]
    [InlineData("it")]
    [InlineData("en")]
    public void Load_ReturnsSupportedPreference(string value)
    {
        using var temp = new TempDir();
        var path = Write(temp, $"{{\"language\":\"{value}\"}}");

        Assert.Equal(value, LanguageSetting.Load(path));
    }

    [Theory]
    [InlineData("fr")]
    [InlineData("IT")]
    [InlineData("42")]
    [InlineData("null")]
    [InlineData("{}")]
    public void Load_InvalidPreferenceReturnsNull(string value)
    {
        using var temp = new TempDir();
        var content = value is "fr" or "IT" or "42" ? $"{{\"language\":\"{value}\"}}" : value;
        var path = Write(temp, content);

        Assert.Null(LanguageSetting.Load(path));
    }

    [Fact]
    public void Load_MissingFileReturnsNull()
    {
        using var temp = new TempDir();

        Assert.Null(LanguageSetting.Load(Path.Combine(temp.Root, "missing.json")));
    }

    [Fact]
    public void Load_OversizedFileReturnsNull()
    {
        using var temp = new TempDir();
        const int maximumFileSize = 64 * 1024;
        var json = "{\"language\":\"en\"}";
        var path = Write(temp, json + new string(' ', maximumFileSize + 1 - json.Length));

        Assert.Null(LanguageSetting.Load(path));
    }

    [Fact]
    public void SaveAndLoad_PersistLanguagePreference()
    {
        using var temp = new TempDir();
        var path = Path.Combine(temp.Root, "settings", "language.json");

        Assert.True(LanguageSetting.Save(path, "it"));
        Assert.Equal("it", LanguageSetting.Load(path));
    }

    [Theory]
    [InlineData("it", "en-US", "it")]
    [InlineData("en", "it-IT", "en")]
    [InlineData("system", "it-IT", "it")]
    [InlineData("system", "en-US", "en")]
    [InlineData("system", "de-DE", "en")]
    [InlineData(null, "it-IT", "it")]
    [InlineData(null, "en-US", "en")]
    public void Resolve_UsesPreferenceOrSystemLanguage(string? preference, string systemLanguage, string expected)
    {
        Assert.Equal(expected, LanguageSetting.Resolve(preference, systemLanguage));
    }

    private static string Write(TempDir temp, string content)
    {
        var path = Path.Combine(temp.Root, $"language-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, content);
        return path;
    }
}
