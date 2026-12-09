using System.Globalization;

namespace GP32.Link.Core.Localization;

public static class UiFormat
{
    public static string Size(long bytes, CultureInfo culture) => bytes switch
    {
        >= ByteUnits.MiB => $"{(bytes / (double)ByteUnits.MiB).ToString("F1", culture)} MiB",
        >= ByteUnits.KiB => $"{(bytes / (double)ByteUnits.KiB).ToString("F1", culture)} KiB",
        _ => $"{bytes.ToString(culture)} B",
    };

    public static string FileDate(DateTime time, CultureInfo culture) =>
        time.ToString(culture.TwoLetterISOLanguageName == "it" ? "dd/MM/yyyy HH:mm" : "yyyy-MM-dd HH:mm", culture);

    public static CultureInfo LanguageCulture(string language) =>
        CultureInfo.GetCultureInfo(string.Equals(language, "it", StringComparison.OrdinalIgnoreCase) ? "it-IT" : "en-US");
}
