using GP32.Link.Core.Logging;

namespace GP32.Link.Core.Localization;

public static class UiMessageSanitizer
{
    private const int MaxStringLength = 300;

    public static UiMessage Sanitize(UiMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return new UiMessage(message.Key, message.Args.Select(SanitizeArgument).ToArray());
    }

    public static string SanitizeText(string? text)
    {
        var masked = TransferLogFormat.MaskForDisplay(text ?? string.Empty);
        if (masked.Length <= MaxStringLength)
            return masked;

        var end = MaxStringLength - 1;
        if (char.IsHighSurrogate(masked[end - 1]) && char.IsLowSurrogate(masked[end]))
            end--;
        return masked[..end] + "…";
    }

    private static object? SanitizeArgument(object? argument) => argument switch
    {
        string text => SanitizeText(text),
        UiMessage nested => Sanitize(nested),
        _ => argument,
    };
}
