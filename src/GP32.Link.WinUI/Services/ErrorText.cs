using GP32.Link.Core.Localization;

namespace GP32.Link.WinUI.Services;

internal static class ErrorText
{
    public static string Status(Exception exception) => Format(ErrorMessages.Status(exception));

    public static string Reason(Exception exception) => Format(ErrorMessages.Describe(exception));

    private static string Format(UiMessage message)
    {
        var sanitized = UiMessageSanitizer.Sanitize(message);
        return LocalizedStrings.Fmt(sanitized.Key, sanitized.Args);
    }
}
