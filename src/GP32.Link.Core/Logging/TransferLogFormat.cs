using System.Globalization;
using System.Text;

namespace GP32.Link.Core.Logging;

public static class TransferLogFormat
{
    public static string FormatLine(TransferLogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return FormattableString.Invariant(
            $"{entry.Time:O} | {FormatFields(entry)}");
    }

    public static string FormatUi(TransferLogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return FormatFields(entry);
    }

    public static string Escape(string value, int maxLen = 1024)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentOutOfRangeException.ThrowIfNegative(maxLen);

        var length = Math.Min(value.Length, maxLen);
        var escaped = new StringBuilder(length);
        foreach (var current in value[..length].EnumerateRunes())
        {
            if (current.Value == '%')
                escaped.Append("%25");
            else if (current.Value == '|')
                escaped.Append("%7C");
            else if (IsMasked(current))
                AppendUnicodeEscape(escaped, current);
            else
                escaped.Append(current.ToString());
        }

        if (length < value.Length)
            escaped.Append("...(+").Append(value.Length - length).Append(')');

        return escaped.ToString();
    }

    public static string MaskForDisplay(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var masked = new StringBuilder(value.Length);
        foreach (var current in value.EnumerateRunes())
            masked.Append(IsMasked(current) ? "?" : current.ToString());
        return masked.ToString();
    }

    private static string FormatFields(TransferLogEntry entry) => FormattableString.Invariant(
        $"command={LogCommandNames.Wire(entry.Command)} | path={Escape(entry.Path)} | bytes={entry.Bytes} | outcome={Escape(entry.Outcome.WireText)} | duration_ms={entry.Duration.TotalMilliseconds:F0}");

    private static bool IsMasked(Rune value) => Rune.GetUnicodeCategory(value) is
        UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;

    private static void AppendUnicodeEscape(StringBuilder builder, Rune value)
    {
        builder.Append(value.Value <= 0xFF ? '%' : "%u");
        builder.Append(value.Value.ToString(value.Value <= 0xFF ? "X2" : "X4", CultureInfo.InvariantCulture));
    }
}
