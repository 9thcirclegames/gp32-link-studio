using GP32.Link.Core.Protocol;
using Xunit;

namespace GP32.Link.Tests;

public class LinkErrorTests
{
    [Theory]
    [InlineData(121, UsbErrorKind.Timeout)]
    [InlineData(1460, UsbErrorKind.Timeout)]
    [InlineData(1167, UsbErrorKind.DeviceGone)]
    [InlineData(433, UsbErrorKind.DeviceGone)]
    [InlineData(31, UsbErrorKind.DeviceFailure)]
    [InlineData(22, UsbErrorKind.DeviceFailure)]
    [InlineData(1117, UsbErrorKind.DeviceFailure)]
    [InlineData(995, UsbErrorKind.Aborted)]
    [InlineData(6, UsbErrorKind.InvalidHandle)]
    [InlineData(9876, UsbErrorKind.Other)]
    public void FromWin32_ClassifiesErrorAndProducesSafeMessage(int code, UsbErrorKind kind)
    {
        var exception = UsbLinkException.FromWin32("read", code);

        Assert.Equal(kind, exception.Kind);
        Assert.Equal(kind == UsbErrorKind.Timeout, exception.IsTimeout);
        Assert.Equal(kind == UsbErrorKind.DeviceGone, exception.IsDeviceGone);
        Assert.Equal(code, exception.Win32Error);
        Assert.Contains(code.ToString(), exception.Message);
        AssertNoControlCharacters(exception.Message);
        Assert.Equal(kind, UsbLinkException.Classify(code));
    }

    [Fact]
    public void LinkExceptions_DeriveFromIOException()
    {
        Assert.True(typeof(IOException).IsAssignableFrom(typeof(UsbLinkException)));
        Assert.True(typeof(IOException).IsAssignableFrom(typeof(Gp32ProtocolException)));
        Assert.True(typeof(IOException).IsAssignableFrom(typeof(Gp32LinkFaultedException)));
    }

    [Fact]
    public void ShortTransfer_HasTypedErrorAndSafeMessage()
    {
        var exception = UsbLinkException.ShortTransfer("write", 12, 256);

        Assert.Equal(UsbErrorKind.ShortTransfer, exception.Kind);
        Assert.Equal(0, exception.Win32Error);
        Assert.Contains("write", exception.Message);
        Assert.Contains("0", exception.Message);
        AssertNoControlCharacters(exception.Message);
    }

    [Fact]
    public void DeviceNotEnumerated_IsDeviceGoneWithZeroError()
    {
        var exception = UsbLinkException.DeviceNotEnumerated("connect");

        Assert.Equal(UsbErrorKind.DeviceGone, exception.Kind);
        Assert.Equal(0, exception.Win32Error);
        Assert.True(exception.IsDeviceGone);
        Assert.Contains("0", exception.Message);
        AssertNoControlCharacters(exception.Message);
    }

    [Fact]
    public void LinkFaulted_CarriesReasonAndEscapesMessage()
    {
        var exception = new Gp32LinkFaultedException("timeout\nraw");

        Assert.Equal("timeout\nraw", exception.Reason);
        AssertNoControlCharacters(exception.Message);
    }

    private static void AssertNoControlCharacters(string value) =>
        Assert.All(value, character => Assert.False(char.IsControl(character)));
}
