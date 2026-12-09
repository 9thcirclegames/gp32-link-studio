using GP32.Link.Core.Fxe;
using GP32.Link.Core.Localization;

namespace GP32.Link.WinUI.Services;

/// <summary>Localized texts for the failures and states reported by the .fxe Core.</summary>
internal static class FxeMessages
{
    public static string Describe(FxeException ex) => Format(ErrorMessages.Describe(ex));

    public static string Describe(FxeProblem problem, string detail = "", string? backupPath = null, string? recoveryPath = null) =>
        Format(ErrorMessages.Describe(new FxeException(problem, detail, backupPath: backupPath, recoveryPath: recoveryPath)));

    private static string Format(UiMessage message)
    {
        var sanitized = UiMessageSanitizer.Sanitize(message);
        return LocalizedStrings.Fmt(sanitized.Key, sanitized.Args);
    }

    public static string KindText(FxePayloadKind kind, string? tag) => kind switch
    {
        FxePayloadKind.Crunched => LocalizedStrings.Fmt(UiKeys.Fxe_KindCrunched, tag ?? "FXP"),
        FxePayloadKind.NotCrunched => LocalizedStrings.Instance[UiKeys.Fxe_KindNotCrunched],
        _ => LocalizedStrings.Instance[UiKeys.Fxe_KindUnknown],
    };
}
