using GP32.Link.Core.Fxe;

namespace GP32.Link.WinUI.Services;

/// <summary>Localized texts for the failures and states reported by the .fxe Core.</summary>
internal static class FxeMessages
{
    public static string Describe(FxeException ex) => Describe(ex.Problem, ex.Message, ex.BackupPath);

    public static string Describe(FxeProblem problem, string detail = "", string? backupPath = null)
    {
        var loc = LocalizedStrings.Instance;
        return problem switch
        {
            FxeProblem.TooShort => loc["Fxe_Err_TooShort"],
            FxeProblem.BadSignature => loc["Fxe_Err_BadSignature"],
            FxeProblem.InvalidSizes => loc["Fxe_Err_InvalidSizes"],
            FxeProblem.TextTooLong => loc["Fxe_Err_TextTooLong"],
            FxeProblem.TextInvalidChars => loc["Fxe_Err_TextChars"],
            FxeProblem.IconInvalid => loc["Fxe_Err_IconInvalid"],
            FxeProblem.FileNotWritable => LocalizedStrings.Fmt("Fxe_Err_FileNotWritable", detail),
            FxeProblem.BackupFailed => LocalizedStrings.Fmt("Fxe_Err_BackupFailed", detail),
            FxeProblem.WriteFailed => LocalizedStrings.Fmt("Fxe_Err_WriteFailed", detail),
            FxeProblem.VerifyFailedRestored => LocalizedStrings.Fmt("Fxe_Err_VerifyRestored", backupPath),
            FxeProblem.VerifyFailedNotRestored => LocalizedStrings.Fmt("Fxe_Err_VerifyNotRestored", backupPath),
            FxeProblem.ReadFailed => LocalizedStrings.Fmt("Fxe_Err_ReadFailed", detail),
            _ => LocalizedStrings.Fmt("Fxe_Err_Generic", detail),
        };
    }

    public static string KindText(FxePayloadKind kind, string? tag) => kind switch
    {
        FxePayloadKind.Crunched => LocalizedStrings.Fmt("Fxe_KindCrunched", tag ?? "FXP"),
        FxePayloadKind.NotCrunched => LocalizedStrings.Instance["Fxe_KindNotCrunched"],
        _ => LocalizedStrings.Instance["Fxe_KindUnknown"],
    };
}
