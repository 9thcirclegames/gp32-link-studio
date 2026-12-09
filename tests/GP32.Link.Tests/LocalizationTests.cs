using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using GP32.Link.Core.Localization;
using Xunit;

namespace GP32.Link.Tests;

public class LocalizationTests
{
    [Fact]
    public void ConstantsAndDictionariesHaveTheSameKeys()
    {
        var fields = KeyFields();
        Assert.NotEmpty(fields);
        var constants = fields.Select(field => (string)field.GetRawConstantValue()!).ToHashSet(StringComparer.Ordinal);

        Assert.Equal(fields.Length, constants.Count);
        Assert.Equal(constants.Order(StringComparer.Ordinal), UiText.Italian.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(constants.Order(StringComparer.Ordinal), UiText.English.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void KeyConstantNamesMatchTheirValues()
    {
        foreach (var field in KeyFields())
            Assert.Equal(field.Name, field.GetRawConstantValue());
    }

    [Fact]
    public void DictionaryValuesAreNonEmptyAndHaveMatchingFormatArguments()
    {
        Assert.All(UiText.Italian, pair => Assert.False(string.IsNullOrEmpty(pair.Value), pair.Key));
        Assert.All(UiText.English, pair => Assert.False(string.IsNullOrEmpty(pair.Value), pair.Key));

        foreach (var key in UiText.Italian.Keys)
        {
            var italian = UiText.Italian[key];
            var english = UiText.English[key];
            var italianIndexes = PlaceholderIndexes(italian);
            var englishIndexes = PlaceholderIndexes(english);
            Assert.Equal(italianIndexes.Order(), englishIndexes.Order());
            AssertFormats(italian, italianIndexes);
            AssertFormats(english, englishIndexes);
        }
    }

    [Fact]
    public void UiTextSourceDoesNotDefineDuplicateKeys()
    {
        var path = Path.Combine(RepoFiles.SourceRoot, "GP32.Link.Core", "Localization", "UiText.cs");
        var source = File.ReadAllText(path);

        AssertNoDuplicates(source, "Italian");
        AssertNoDuplicates(source, "English");
    }

    [Fact]
    public void EveryKeyIsUsed()
    {
        var used = FindUsedKeys();
        var unused = UiText.Italian.Keys.Except(used, StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
        Assert.Empty(unused);
    }

    [Fact]
    public void XamlKeysExist()
    {
        var keys = UiText.Italian.Keys.ToHashSet(StringComparer.Ordinal);
        var xamlKeys = Directory.EnumerateFiles(RepoFiles.SourceRoot, "*.xaml", SearchOption.AllDirectories)
            .SelectMany(path => Regex.Matches(File.ReadAllText(path), @"L\[(\w+)\]").Select(match => match.Groups[1].Value));
        Assert.All(xamlKeys, key => Assert.Contains(key, keys));
    }

    [Fact]
    public void NoStringLiteralKeysRemainInWinUiCode()
    {
        var keyPattern = new Regex("\\\"(Menu|Tb|Tt|Col|Type|Ctx|Pane|Badge|Tab|Opt|Msg|Dlg|Status|Fxe|Fmt|Log|Sync|Xfer|App|Acc|Err)_\\w+\\\"");
        var localizationFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            Path.Combine(RepoFiles.SourceRoot, "GP32.Link.WinUI", "Services", "LocalizedStrings.cs"),
            Path.Combine(RepoFiles.SourceRoot, "GP32.Link.WinUI", "Services", "FxeMessages.cs"),
        };
        var sourceFiles = Directory.EnumerateFiles(Path.Combine(RepoFiles.SourceRoot, "GP32.Link.WinUI"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !localizationFiles.Contains(path));

        foreach (var path in sourceFiles)
            Assert.Empty(keyPattern.Matches(File.ReadAllText(path)));
    }

    private static FieldInfo[] KeyFields() => typeof(UiKeys).GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(field => field.IsLiteral && !field.IsInitOnly && field.FieldType == typeof(string))
        .ToArray();

    private static HashSet<string> FindUsedKeys()
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        var corePattern = new Regex(@"UiKeys\.(\w+)");
        var xamlPattern = new Regex(@"L\[(\w+)\]");
        foreach (var path in Directory.EnumerateFiles(RepoFiles.SourceRoot, "*.cs", SearchOption.AllDirectories))
            foreach (Match match in corePattern.Matches(File.ReadAllText(path)))
                used.Add(match.Groups[1].Value);
        foreach (var path in Directory.EnumerateFiles(RepoFiles.SourceRoot, "*.xaml", SearchOption.AllDirectories))
            foreach (Match match in xamlPattern.Matches(File.ReadAllText(path)))
                used.Add(match.Groups[1].Value);
        return used;
    }

    private static HashSet<int> PlaceholderIndexes(string text) => Regex.Matches(text, @"(?<!\{)\{(\d+)(?:[,}:])")
        .Select(match => int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture))
        .ToHashSet();

    private static void AssertFormats(string text, HashSet<int> indexes)
    {
        var args = Enumerable.Range(0, indexes.Count == 0 ? 0 : indexes.Max() + 1)
            .Select(index => (object?)$"arg{index}")
            .ToArray();
        Assert.NotNull(string.Format(CultureInfo.InvariantCulture, text, args));
    }

    private static void AssertNoDuplicates(string source, string language)
    {
        var match = Regex.Match(source,
            $@"public static IReadOnlyDictionary<string, string> {language}\s*\{{\s*get;\s*\}}\s*=\s*new[^{{]*\{{(.*?)^\s*\}};",
            RegexOptions.Singleline | RegexOptions.Multiline);
        Assert.True(match.Success, $"Could not find the {language} dictionary initializer.");
        var keys = Regex.Matches(match.Groups[1].Value, @"^\s*\[""([^""]+)""\]\s*=", RegexOptions.Multiline)
            .Select(key => key.Groups[1].Value);
        var duplicates = keys.GroupBy(key => key, StringComparer.Ordinal).Where(group => group.Count() > 1).Select(group => group.Key);
        Assert.Empty(duplicates);
    }
}
