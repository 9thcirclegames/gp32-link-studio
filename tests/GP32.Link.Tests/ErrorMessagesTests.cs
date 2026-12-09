using GP32.Link.Core.Fxe;
using GP32.Link.Core.Localization;
using GP32.Link.Core.Protocol;
using GP32.Link.Core.Sync;
using Xunit;

namespace GP32.Link.Tests;

public class ErrorMessagesTests
{
    [Theory]
    [InlineData(121, "Err_UsbTimeout", 0)]
    [InlineData(1167, "Err_UsbDeviceGone", 0)]
    [InlineData(5, "Err_UsbFailure", 1)]
    public void Describe_MapsUsbErrorsByKind(int win32Error, string key, int argumentCount)
    {
        var message = ErrorMessages.Describe(UsbLinkException.FromWin32("read", win32Error));

        Assert.Equal(key, message.Key);
        Assert.Equal(argumentCount, message.Args.Length);
        if (key == "Err_UsbFailure")
            Assert.Equal(win32Error, message.Args[0]);
    }

    [Theory]
    [InlineData(0xFF, "Err_GpRefused")]
    [InlineData(0xFE, "Err_GpRefused")]
    [InlineData(0x21, "Err_Protocol")]
    public void Describe_FormatsTheProtocolReply(int reply, string key)
    {
        var message = ErrorMessages.Describe(new Gp32ProtocolException("protocol failure", (byte)reply));

        Assert.Equal(key, message.Key);
        Assert.Equal($"0x{reply:X2}", message.Args[0]);
    }

    [Fact]
    public void Describe_MapsLinkFaultAndStatusWrapsUsbDescriptions()
    {
        Assert.Equal("Msg_UsbUncertain", ErrorMessages.Describe(new Gp32LinkFaultedException("out of sync")).Key);

        var status = ErrorMessages.Status(UsbLinkException.FromWin32("read", 121));
        Assert.Equal("Msg_UsbError", status.Key);
        var detail = Assert.IsType<UiMessage>(Assert.Single(status.Args));
        Assert.Equal("Err_UsbTimeout", detail.Key);
    }

    [Fact]
    public void Describe_MapsSessionFailures()
    {
        var notConnected = ErrorMessages.Describe(new Gp32SessionException(
            SessionFailure.NotConnected, "not connected"));
        Assert.Equal("Msg_NotConnected", notConnected.Key);

        var linkLost = ErrorMessages.Describe(new Gp32SessionException(
            SessionFailure.LinkLost,
            "link lost",
            UsbLinkException.FromWin32("read", 121)));
        Assert.Equal("Msg_UsbError", linkLost.Key);
        var nested = Assert.IsType<UiMessage>(Assert.Single(linkLost.Args));
        Assert.Equal("Err_UsbTimeout", nested.Key);

        var superseded = ErrorMessages.Describe(new Gp32SessionException(
            SessionFailure.Superseded, "superseded"));
        Assert.Equal("Err_SessionSuperseded", superseded.Key);
    }

    [Fact]
    public void Describe_MapsEveryFxeProblemExceptNone()
    {
        var expected = new Dictionary<FxeProblem, string>
        {
            [FxeProblem.ReadFailed] = "Fxe_Err_ReadFailed",
            [FxeProblem.TooShort] = "Fxe_Err_TooShort",
            [FxeProblem.BadSignature] = "Fxe_Err_BadSignature",
            [FxeProblem.InvalidSizes] = "Fxe_Err_InvalidSizes",
            [FxeProblem.TextTooLong] = "Fxe_Err_TextTooLong",
            [FxeProblem.TextInvalidChars] = "Fxe_Err_TextChars",
            [FxeProblem.IconInvalid] = "Fxe_Err_IconInvalid",
            [FxeProblem.FileNotWritable] = "Fxe_Err_FileNotWritable",
            [FxeProblem.BackupFailed] = "Fxe_Err_BackupFailed",
            [FxeProblem.WriteFailed] = "Fxe_Err_WriteFailed",
            [FxeProblem.VerifyFailedRestored] = "Fxe_Err_VerifyRestored",
            [FxeProblem.VerifyFailedNotRestored] = "Fxe_Err_VerifyNotRestored",
            [FxeProblem.FileChanged] = "Fxe_Err_FileChanged",
        };

        Assert.Equal(Enum.GetValues<FxeProblem>().Where(problem => problem != FxeProblem.None).ToHashSet(), expected.Keys.ToHashSet());
        foreach (var (problem, key) in expected)
        {
            var message = ErrorMessages.Describe(new FxeException(problem, "detail", backupPath: "backup", recoveryPath: "recovery"));
            Assert.Equal(key, message.Key);
        }

        Assert.Equal("Fxe_Err_VerifyNotRestored",
            ErrorMessages.Describe(new FxeException(FxeProblem.VerifyFailedNotRestored, "detail", backupPath: "backup", recoveryPath: "recovery")).Key);
        var verifyArgs = ErrorMessages.Describe(new FxeException(
            FxeProblem.VerifyFailedNotRestored, "detail", backupPath: "backup", recoveryPath: "recovery")).Args;
        Assert.Equal(new object?[] { "backup", "recovery" }, verifyArgs);
    }

    [Fact]
    public void Describe_MapsSyncFailuresAndAbortInnerExceptions()
    {
        var incomplete = ErrorMessages.Describe(new IncompleteListingException(@"gp:\GAME"));
        Assert.Equal("Sync_ErrIncomplete", incomplete.Key);
        Assert.Equal(new object?[] { @"gp:\GAME", Gp32Limits.MaxListingEntries }, incomplete.Args);

        var limit = ErrorMessages.Describe(new SyncLimitException(SyncLimit.Entries));
        Assert.Equal("Sync_ErrLimit", limit.Key);
        Assert.Equal(new object?[] { TreeWalker.MaxNodes, TreeWalker.MaxDepth }, limit.Args);

        var inner = ErrorMessages.Describe(UsbLinkException.FromWin32("read", 121));
        var abort = ErrorMessages.Describe(new SyncAbortException("sync stopped", UsbLinkException.FromWin32("read", 121)));
        Assert.Equal(inner.Key, abort.Key);
        Assert.Equal(inner.Args, abort.Args);

        var withoutInner = new SyncAbortException("sync stopped");
        var fallback = ErrorMessages.Describe(withoutInner);
        Assert.Equal("Msg_Error", fallback.Key);
        Assert.Equal(withoutInner.Message, Assert.Single(fallback.Args));
    }

    [Fact]
    public void Describe_MapsCancellationAndRawFallback()
    {
        Assert.Equal("Xfer_CancelledNoCopy", ErrorMessages.Describe(new OperationCanceledException()).Key);

        var message = ErrorMessages.Describe(new InvalidOperationException("unexpected"));
        Assert.Equal("Msg_Error", message.Key);
        Assert.Equal("unexpected", Assert.Single(message.Args));
    }

    [Fact]
    public void Describe_MapsSessionFailuresWithGenerationMetadata()
    {
        var notConnected = ErrorMessages.Describe(new Gp32SessionException(
            SessionFailure.NotConnected, "not connected", generation: 4));
        var linkLost = ErrorMessages.Describe(new Gp32SessionException(
            SessionFailure.LinkLost,
            "link lost",
            UsbLinkException.FromWin32("read", 121),
            generation: 5));
        var superseded = ErrorMessages.Describe(new Gp32SessionException(
            SessionFailure.Superseded, "superseded", generation: 6));

        Assert.Equal("Msg_NotConnected", notConnected.Key);
        Assert.Equal("Msg_UsbError", linkLost.Key);
        Assert.Equal("Err_SessionSuperseded", superseded.Key);
    }
}
