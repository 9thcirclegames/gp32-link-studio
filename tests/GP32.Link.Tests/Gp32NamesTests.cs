using GP32.Link.Core.Sync;
using Xunit;

namespace GP32.Link.Tests;

public class Gp32NamesTests
{
    [Theory]
    [InlineData("GAME", true)]
    [InlineData("GPMM", true)]
    [InlineData("12345678", true)]
    [InlineData("123456789", false)]
    [InlineData("MY.GAME", false)]
    [InlineData("MY GAME", false)]
    [InlineData("", false)]
    public void Folders_AreEightCharactersWithoutDot(string name, bool valid) =>
        Assert.Equal(valid, Gp32Names.IsValid83(name, isDirectory: true));

    [Theory]
    [InlineData("DONKEY~1.7Z", true)]
    [InlineData("test_u58.txt", true)]
    [InlineData("GAME.FXE", true)]
    [InlineData("NOEXT", true)]
    [InlineData("12345678.123", true)]
    [InlineData("123456789.fxe", false)]
    [InlineData("A.FXEX", false)]
    [InlineData("A.B.FXE", false)]
    [InlineData("A.", false)]
    [InlineData(".FXE", false)]
    [InlineData("MY GAME.FXE", false)]
    [InlineData("caf\u00e9.fxe", false)]
    [InlineData("A+B.FXE", false)]
    public void Files_FollowEightDotThree(string name, bool valid) =>
        Assert.Equal(valid, Gp32Names.IsValid83(name, isDirectory: false));

    [Fact]
    public void PathLimit_LeavesRoomInThePacket()
    {
        Assert.True(Gp32Names.IsWithinPathLimit(new string('A', Gp32Names.MaxRelativePathLength)));
        Assert.False(Gp32Names.IsWithinPathLimit(new string('A', Gp32Names.MaxRelativePathLength + 1)));
    }
}
