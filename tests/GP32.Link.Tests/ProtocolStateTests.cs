using GP32.Link.Core.Protocol;
using GP32.Link.Core.Sync;
using Xunit;

namespace GP32.Link.Tests;

public sealed class ProtocolStateTests
{
    [Fact]
    public async Task BusyGuardRejectsConcurrentCallWithoutDisturbingOwner()
    {
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var fake = new FakeTransport();
        fake.Reply(() =>
        {
            entered.Set();
            if (!release.Wait(TimeSpan.FromSeconds(5)))
                throw new TimeoutException("Timed out waiting for the test to release the fake read.");
            return FakeTransport.Info();
        });
        var protocol = new Gp32Protocol(fake);
        var first = Task.Run(protocol.GetInfo);

        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
            var writesBeforeSecondCall = fake.Writes.Count;
            Assert.Throws<InvalidOperationException>(() => protocol.GetInfo());
            Assert.Equal(writesBeforeSecondCall, fake.Writes.Count);
        }
        finally
        {
            release.Set();
        }

        Assert.Equal(new SmcInfo(2_000, 1_000, 1_000), await first.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.False(protocol.IsFaulted);
    }

    [Fact]
    public void EveryPublicOperationRejectsFaultedProtocolWithoutWriting()
    {
        var fake = new FakeTransport();
        fake.Reply((byte)Gp32Command.Refused);
        var protocol = new Gp32Protocol(fake);
        Assert.Throws<Gp32ProtocolException>(() => protocol.GetInfo());
        Assert.True(protocol.IsFaulted);
        Assert.NotNull(protocol.FaultReason);
        var writesBefore = fake.Writes.Count;

        Action<Gp32Protocol>[] calls =
        [
            value => value.GetInfo(),
            value => value.GetIds(),
            value => value.GetSmcId(),
            value => value.EndLinkMode(),
            value => value.DirList(null),
            value => value.ListDirectory(null),
            value => value.GetFileAsync("X", new MemoryStream()).GetAwaiter().GetResult(),
            value => value.PutFileAsync("missing", "GAME").GetAwaiter().GetResult(),
            value => value.PutDataAsync([1], "GAME", "A.BIN").GetAwaiter().GetResult(),
            value => value.MkDir("GAME"),
            value => value.RmDir("GAME"),
            value => value.FileInfo("A.BIN"),
            value => value.RmFile("A.BIN"),
            value => value.Format(),
            value => value.RunFile("missing"),
            value => value.RunFileBytes([1]),
            value => value.RunData([1]),
        ];

        foreach (var call in calls)
            Assert.Throws<Gp32LinkFaultedException>(() => call(protocol));

        Assert.Equal(writesBefore, fake.Writes.Count);
    }

    [Fact]
    public void RequiresReconnectUsesExceptionTypesAndFaultStateOnly()
    {
        var fake = new FakeTransport();
        var protocol = new Gp32Protocol(fake);
        Assert.True(protocol.RequiresReconnect(UsbLinkException.FromWin32("read", 1167)));
        Assert.True(protocol.RequiresReconnect(new Gp32LinkFaultedException("unavailable")));
        Assert.False(protocol.RequiresReconnect(new IOException("device returned 0xFE")));
        Assert.False(protocol.RequiresReconnect(new FileNotFoundException("0xFE.fxe")));
        Assert.False(protocol.RequiresReconnect(new OperationCanceledException()));
        Assert.False(protocol.RequiresReconnect(new ArgumentException()));

        fake.Reply((byte)Gp32Command.Refused);
        Assert.Throws<Gp32ProtocolException>(() => protocol.GetInfo());
        Assert.True(protocol.RequiresReconnect(new OperationCanceledException()));
        Assert.True(protocol.RequiresReconnect(new ArgumentException()));
    }

    [Fact]
    public void UsbTransportExceptionDuringReadFaultsProtocol()
    {
        var fake = new FakeTransport();
        fake.ThrowOnRead(UsbLinkException.FromWin32("read", 1167));
        var protocol = new Gp32Protocol(fake);

        Assert.Throws<UsbLinkException>(() => protocol.GetInfo());

        Assert.True(protocol.IsFaulted);
        Assert.True(protocol.RequiresReconnect(new IOException("unrelated")));
    }

    [Fact]
    public void ConvertTo83MatchesSharedNameHelperAndDigitInjection()
    {
        Assert.Equal(Gp32Names.ToValid83("already.txt"), Gp32Protocol.ConvertTo83("already.txt"));

        var protocolDigits = 0;
        var helperDigits = 0;
        var converted = Gp32Protocol.ConvertTo83("verylongfilename.txt", () => ++protocolDigits % 10);
        var expected = Gp32Names.ToValid83("verylongfilename.txt", () => ++helperDigits % 10);

        Assert.Equal(expected, converted);
        Assert.Equal(2, protocolDigits);
        Assert.Equal(2, helperDigits);
    }

    [Fact]
    public void ShortReadPacketFaultsProtocol()
    {
        var fake = new FakeTransport();
        fake.Reply([1, 2, 3]);
        var protocol = new Gp32Protocol(fake);

        Assert.Throws<Gp32ProtocolException>(() => protocol.GetInfo());

        Assert.True(protocol.IsFaulted);
    }
}
