using GP32.Link.Core.Logging;
using Xunit;

namespace GP32.Link.Tests;

public sealed class TransferLogFormatTests
{
    [Fact]
    public void FormatLine_UsesStableInvariantWireFormat()
    {
        var entry = new TransferLogEntry(
            DateTimeOffset.Parse("2026-12-09T10:20:30.1234567+01:00", System.Globalization.CultureInfo.InvariantCulture),
            LogCommand.Get,
            @"gp:\GAME\X",
            1234,
            LogOutcome.Ok("saved"),
            TimeSpan.FromMilliseconds(12.6));

        Assert.Equal(
            "2026-12-09T10:20:30.1234567+01:00 | command=get | path=gp:\\GAME\\X | bytes=1234 | outcome=ok saved | duration_ms=13",
            TransferLogFormat.FormatLine(entry));
    }

    [Theory]
    [InlineData(LogCommand.Ls, "ls")]
    [InlineData(LogCommand.Get, "get")]
    [InlineData(LogCommand.Put, "put")]
    [InlineData(LogCommand.Rm, "rm")]
    [InlineData(LogCommand.Rmdir, "rmdir")]
    [InlineData(LogCommand.Mkdir, "mkdir")]
    [InlineData(LogCommand.Info, "info")]
    [InlineData(LogCommand.Ids, "ids")]
    [InlineData(LogCommand.EndLink, "end-link")]
    [InlineData(LogCommand.Run, "run")]
    [InlineData(LogCommand.FxeEdit, "fxe-edit")]
    [InlineData(LogCommand.Sync, "sync")]
    [InlineData(LogCommand.Upload, "upload")]
    [InlineData(LogCommand.Download, "download")]
    public void WireName_IsPinned(LogCommand command, string expected) =>
        Assert.Equal(expected, LogCommandNames.Wire(command));

    [Fact]
    public void EveryEnumValueHasAUniqueWireName()
    {
        var commands = Enum.GetValues<LogCommand>();
        var names = commands.Select(LogCommandNames.Wire).ToArray();

        Assert.Equal(commands.Length, names.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(commands.Length, names.Count(name => name.Length > 0));
    }

    [Fact]
    public void Outcomes_HaveStableWireForms()
    {
        Assert.Equal("ok", LogOutcome.Ok().WireText);
        Assert.Equal("ok details", LogOutcome.Ok("details").WireText);
        Assert.Equal("incomplete partial", LogOutcome.Incomplete("partial").WireText);
        Assert.Equal("error: failed", LogOutcome.Error("failed").WireText);
    }

    [Fact]
    public void FormatLine_EscapesForgeryDelimitersAndUnicodeControls()
    {
        const string forbidden = " | outcome=ok | \r\n\u0085\u2028\u202e\u200b%";
        var entry = new TransferLogEntry(
            DateTimeOffset.UnixEpoch,
            LogCommand.Put,
            forbidden,
            1,
            LogOutcome.Error(forbidden),
            TimeSpan.Zero);

        var line = TransferLogFormat.FormatLine(entry);

        var fields = line.Split(" | ", StringSplitOptions.None);
        Assert.Equal(6, fields.Length);
        Assert.Equal("path= %7C outcome=ok %7C %0D%0A%85%u2028%u202E%u200B%25", fields[2]);
        Assert.Equal("outcome=error:  %7C outcome=ok %7C %0D%0A%85%u2028%u202E%u200B%25", fields[4]);
        Assert.DoesNotContain('\r', line);
        Assert.DoesNotContain('\n', line);
        Assert.DoesNotContain('\u0085', line);
        Assert.DoesNotContain('\u2028', line);
        Assert.DoesNotContain('\u202e', line);
        Assert.DoesNotContain('\u200b', line);
        Assert.Contains("%7C", line);
        Assert.Contains("%25", line);
        Assert.Contains("%0D%0A", line);
        Assert.Contains("%85", line);
        Assert.Contains("%u2028", line);
        Assert.Contains("%u202E", line);
        Assert.Contains("%u200B", line);
    }

    [Fact]
    public void FormatLine_HostileInputsKeepTheSixFieldBoundary()
    {
        string[] hostileInputs = ["|", "\r\n", "\u0085", "\u2028", "\u202e", "\u200b", "%", "\U000E0001"];

        foreach (var hostile in hostileInputs)
        {
            var entry = new TransferLogEntry(
                DateTimeOffset.UnixEpoch,
                LogCommand.Put,
                hostile,
                1,
                LogOutcome.Error(hostile),
                TimeSpan.Zero);
            var line = TransferLogFormat.FormatLine(entry);

            Assert.Equal(6, line.Split(" | ", StringSplitOptions.None).Length);
            Assert.DoesNotContain('\r', line);
            Assert.DoesNotContain('\n', line);
        }
    }

    [Fact]
    public void Escape_PreservesReadableUnicodeBackslashesAndSpaces()
    {
        Assert.Equal(@"gp:\GAME\Café File", TransferLogFormat.Escape(@"gp:\GAME\Café File"));
    }

    [Fact]
    public void Escape_TruncatesBeforeEscapingAndDoesNotSplitEscapeSequences()
    {
        Assert.Equal("%25%7C...(+1)", TransferLogFormat.Escape("%|x", maxLen: 2));
        Assert.Equal("%25...(+1)", TransferLogFormat.Escape("%x", maxLen: 1));
    }

    [Fact]
    public void MaskForDisplay_ReplacesUnicodeLineSeparatorsAndFormattingControls()
    {
        Assert.Equal("a?b?c?d?e", TransferLogFormat.MaskForDisplay("a\u2028b\u202ec\u200bd\u0085e"));
        Assert.Equal("?", TransferLogFormat.MaskForDisplay("\U000E0001"));
        Assert.Equal("%uE0001", TransferLogFormat.Escape("\U000E0001"));
    }

    [Fact]
    public void FormatUi_UsesTheTimestampFreeEscapedVariant()
    {
        var entry = new TransferLogEntry(
            DateTimeOffset.UnixEpoch,
            LogCommand.Ls,
            "gp:\\|bad",
            0,
            LogOutcome.Ok(),
            TimeSpan.Zero);

        Assert.Equal("command=ls | path=gp:\\%7Cbad | bytes=0 | outcome=ok | duration_ms=0", TransferLogFormat.FormatUi(entry));
    }

    [Fact]
    public void Limits_KeepApplicationLogsAndPreviewBounded()
    {
        Assert.Equal(1024 * 1024, LogLimits.TransferLogMaxBytes);
        Assert.Equal(3, LogLimits.TransferLogArchives);
        Assert.Equal(2 * 1024 * 1024, LogLimits.TransferDebugLogMaxBytes);
        Assert.Equal(2, LogLimits.TransferDebugLogArchives);
        Assert.Equal(200, LogLimits.PreviewMaxLines);
        Assert.Equal(256 * 1024, LogLimits.PreviewMaxBytes);
    }
}
