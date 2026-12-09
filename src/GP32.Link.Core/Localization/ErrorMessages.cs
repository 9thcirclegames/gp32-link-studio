using System.Globalization;
using GP32.Link.Core.Fxe;
using GP32.Link.Core.Protocol;
using GP32.Link.Core.Sync;

namespace GP32.Link.Core.Localization;

public static class ErrorMessages
{
    public static UiMessage Describe(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception switch
        {
            Gp32SessionException session => DescribeSession(session),
            UsbLinkException usb => DescribeUsb(usb),
            Gp32LinkFaultedException => new(UiKeys.Msg_UsbUncertain, []),
            Gp32ProtocolException protocol => DescribeProtocol(protocol),
            FxeException fxe => DescribeFxe(fxe),
            IncompleteListingException incomplete => new(
                UiKeys.Sync_ErrIncomplete, [incomplete.Directory, Gp32Limits.MaxListingEntries]),
            SyncLimitException => new(UiKeys.Sync_ErrLimit, [TreeWalker.MaxNodes, TreeWalker.MaxDepth]),
            SyncAbortException { InnerException: { } inner } => Describe(inner),
            SyncAbortException abort => new(UiKeys.Msg_Error, [abort.Message]),
            OperationCanceledException => new(UiKeys.Xfer_CancelledNoCopy, []),
            // Untyped Core exceptions keep their BCL message until those throw sites gain typed failures.
            _ => new(UiKeys.Msg_Error, [exception.Message]),
        };
    }

    public static UiMessage Status(Exception exception) => exception is UsbLinkException
        ? new(UiKeys.Msg_UsbError, [Describe(exception)])
        : Describe(exception);

    private static UiMessage DescribeUsb(UsbLinkException exception) => exception.Kind switch
    {
        UsbErrorKind.Timeout => new(UiKeys.Err_UsbTimeout, []),
        UsbErrorKind.DeviceGone => new(UiKeys.Err_UsbDeviceGone, []),
        _ => new(UiKeys.Err_UsbFailure, [exception.Win32Error]),
    };

    private static UiMessage DescribeSession(Gp32SessionException exception) => exception.Failure switch
    {
        SessionFailure.NotConnected => new(UiKeys.Msg_NotConnected, []),
        SessionFailure.LinkLost => new(UiKeys.Msg_UsbError,
            [Describe(exception.InnerException ?? new Exception(exception.Message))]),
        SessionFailure.Superseded => new(UiKeys.Err_SessionSuperseded, []),
        _ => new(UiKeys.Msg_Error, [exception.Message]),
    };

    private static UiMessage DescribeProtocol(Gp32ProtocolException exception)
    {
        if (exception.Reply is not { } reply)
            return new UiMessage(UiKeys.Msg_Error, [exception.Message]);

        var formattedReply = "0x" + reply.ToString("X2", CultureInfo.InvariantCulture);
        return reply == (byte)Gp32Command.Refused || reply == (byte)Gp32Command.BadPath
            ? new UiMessage(UiKeys.Err_GpRefused, [formattedReply])
            : new UiMessage(UiKeys.Err_Protocol, [formattedReply]);
    }

    private static UiMessage DescribeFxe(FxeException exception) => exception.Problem switch
    {
        FxeProblem.ReadFailed => new(UiKeys.Fxe_Err_ReadFailed, [exception.Message]),
        FxeProblem.TooShort => new(UiKeys.Fxe_Err_TooShort, []),
        FxeProblem.BadSignature => new(UiKeys.Fxe_Err_BadSignature, []),
        FxeProblem.InvalidSizes => new(UiKeys.Fxe_Err_InvalidSizes, []),
        FxeProblem.TextTooLong => new(UiKeys.Fxe_Err_TextTooLong, [FxeLayout.NameLength]),
        FxeProblem.TextInvalidChars => new(UiKeys.Fxe_Err_TextChars, []),
        FxeProblem.IconInvalid => new(UiKeys.Fxe_Err_IconInvalid, []),
        FxeProblem.FileNotWritable => new(UiKeys.Fxe_Err_FileNotWritable, [exception.Message]),
        FxeProblem.BackupFailed => new(UiKeys.Fxe_Err_BackupFailed, [exception.Message]),
        FxeProblem.WriteFailed => new(UiKeys.Fxe_Err_WriteFailed, [exception.Message]),
        FxeProblem.VerifyFailedRestored => new(UiKeys.Fxe_Err_VerifyRestored, [exception.BackupPath]),
        FxeProblem.VerifyFailedNotRestored => new(
            UiKeys.Fxe_Err_VerifyNotRestored, [exception.BackupPath, exception.RecoveryPath]),
        FxeProblem.FileChanged => new(UiKeys.Fxe_Err_FileChanged, []),
        _ => new(UiKeys.Fxe_Err_Generic, [exception.Message]),
    };
}
