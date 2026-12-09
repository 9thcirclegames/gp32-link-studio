using GP32.Link.Core.Localization;
using GP32.Link.Core.Logging;
using Xunit;

namespace GP32.Link.Tests;

public sealed class UiMessageSanitizerTests
{
    [Fact]
    public void SanitizeText_MasksControlsAndMapsNullToEmpty()
    {
        Assert.Equal("a??b?c", UiMessageSanitizer.SanitizeText("a\r\nb\u2028c"));
        Assert.Equal(string.Empty, UiMessageSanitizer.SanitizeText(null));
        Assert.Equal(string.Empty, UiMessageSanitizer.SanitizeText(string.Empty));
    }

    [Fact]
    public void SanitizeText_MasksDirectionalAndInvisibleFormatCharacters()
    {
        const string formatting = "\u202A\u202B\u202C\u202D\u202E\u2066\u2067\u2068\u2069"
            + "\u200B\u200C\u200D\u200E\u200F\u2028\u2029\uFEFF\u061C";

        Assert.Equal(new string('?', formatting.Length), UiMessageSanitizer.SanitizeText(formatting));
        Assert.Equal("caffè 😀 漢字", UiMessageSanitizer.SanitizeText("caffè 😀 漢字"));

        var escaped = TransferLogFormat.Escape("filename\r\n|%");
        var sanitized = UiMessageSanitizer.SanitizeText(escaped);

        Assert.Equal("filename%0D%0A%7C%25", sanitized);
        Assert.Equal(sanitized, UiMessageSanitizer.SanitizeText(sanitized));
    }

    [Fact]
    public void SanitizeText_CapsWithoutSplittingSurrogatePairsAndIsIdempotent()
    {
        var value = new string('a', 298) + "😀tail";

        var sanitized = UiMessageSanitizer.SanitizeText(value);

        Assert.Equal(new string('a', 298) + "…", sanitized);
        Assert.Equal(300, UiMessageSanitizer.SanitizeText(new string('a', 301)).Length);
        Assert.Equal(sanitized, UiMessageSanitizer.SanitizeText(sanitized));
    }

    [Fact]
    public void Sanitize_MasksControlsAndPreservesNullAndEmptyArguments()
    {
        var message = new UiMessage("Outer", ["a\r\nb\u2028c", null, ""]);

        var sanitized = UiMessageSanitizer.Sanitize(message);

        Assert.Equal(new object?[] { "a??b?c", null, "" }, sanitized.Args);
    }

    [Fact]
    public void Sanitize_CapsStringsWithoutSplittingSurrogatePairs()
    {
        var value = new string('a', 298) + "😀tail";

        var sanitized = UiMessageSanitizer.Sanitize(new UiMessage("Message", [value]));
        var plain = UiMessageSanitizer.Sanitize(new UiMessage("Message", [new string('a', 301)]));

        Assert.Equal(new string('a', 298) + "…", Assert.IsType<string>(Assert.Single(sanitized.Args)));
        var plainText = Assert.IsType<string>(Assert.Single(plain.Args));
        Assert.Equal(300, plainText.Length);
        Assert.EndsWith("…", plainText);
    }

    [Fact]
    public void Sanitize_RecursesAndIsIdempotent()
    {
        var nested = new UiMessage("Nested", ["bad\rvalue"]);
        var message = new UiMessage("Outer", [nested]);

        var sanitized = UiMessageSanitizer.Sanitize(message);

        var sanitizedNested = Assert.IsType<UiMessage>(Assert.Single(sanitized.Args));
        Assert.Equal("bad?value", Assert.Single(sanitizedNested.Args));
        var sanitizedTwice = UiMessageSanitizer.Sanitize(sanitized);
        var sanitizedNestedTwice = Assert.IsType<UiMessage>(Assert.Single(sanitizedTwice.Args));
        Assert.Equal(sanitized.Key, sanitizedTwice.Key);
        Assert.Equal(sanitizedNested.Key, sanitizedNestedTwice.Key);
        Assert.Equal(Assert.Single(sanitizedNested.Args), Assert.Single(sanitizedNestedTwice.Args));
    }

    [Fact]
    public void Escape_ProtectsUiLogArgumentsFromExtraFieldsAndLines()
    {
        var escaped = TransferLogFormat.Escape("a|b|c\r\n");
        var line = $"name={escaped} | result=failed";

        Assert.Equal("a%7Cb%7Cc%0D%0A", escaped);
        Assert.DoesNotContain('|', escaped);
        Assert.DoesNotContain('\r', escaped);
        Assert.DoesNotContain('\n', escaped);
        Assert.Equal(2, line.Split(" | ", StringSplitOptions.None).Length);
        Assert.Single(line.Split('\n'));
    }
}
