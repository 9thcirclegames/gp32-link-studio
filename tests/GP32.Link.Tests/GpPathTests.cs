using GP32.Link.Core.Protocol;
using GP32.Link.Core.Sync;
using Xunit;

namespace GP32.Link.Tests;

public class GpPathTests
{
    [Fact]
    public void ToWire_KeepsMkGpPathQuirks()
    {
        Assert.Equal(@"gp:\", GpPath.ToWire(null, false));
        Assert.Equal(@"gp:\", GpPath.ToWire("", true));
        Assert.Equal(@"gp:\gp32\games", GpPath.ToWire("/gp32/games", false));
        Assert.Equal(@"gp:\gp32\games\", GpPath.ToWire("/gp32/games", true));
        Assert.Equal(@"gp:\test", GpPath.ToWire(@"gp:\test", false));
        Assert.Equal(@"gp:\test\", GpPath.ToWire(@"gp:\test", true));
        Assert.Equal(@"gp:\GP:\TEST", GpPath.ToWire(@"GP:\TEST", false));
    }

    [Theory]
    [InlineData("", @"gp:\")]
    [InlineData(null, @"gp:\")]
    [InlineData("gp:", @"gp:\")]
    [InlineData(@"gp:\", @"gp:\")]
    [InlineData(@"GP:\game\", @"gp:\game")]
    [InlineData("gp:/GAME//SUB/", @"gp:\GAME\SUB")]
    [InlineData("GAME", @"gp:\GAME")]
    [InlineData(@"gp:\GAME\..", @"gp:\")]
    [InlineData(@"gp:\..", @"gp:\")]
    [InlineData(@"gp:\GAME\.\SUB", @"gp:\GAME\SUB")]
    [InlineData("  \t\r\n", @"gp:\")]
    public void Normalize_UsesCanonicalCardRoot(string? path, string expected) =>
        Assert.Equal(expected, GpPath.Normalize(path));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("gp:")]
    [InlineData(@"GP:\")]
    [InlineData(@"gp:\GAME\..")]
    public void IsRoot_RecognizesNormalizedRoot(string? path) => Assert.True(GpPath.IsRoot(path));

    [Theory]
    [InlineData("GAME")]
    [InlineData(@"gp:\GAME")]
    public void IsRoot_RejectsNonRoot(string path) => Assert.False(GpPath.IsRoot(path));

    [Fact]
    public void Combine_NormalizesDirectoryAndAddsName()
    {
        Assert.Equal(@"gp:\GAME", GpPath.Combine(GpPath.Root, "GAME"));
        Assert.Equal(@"gp:\GAME\SUB", GpPath.Combine(@"gp:\GAME", "SUB"));
        Assert.Equal(@"gp:\GAME\SUB", GpPath.Combine(@"gp:\GAME\", "SUB"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("A\\B")]
    [InlineData("A/B")]
    [InlineData("A:B")]
    public void Combine_RejectsInvalidName(string name) =>
        Assert.Throws<ArgumentException>(() => GpPath.Combine(GpPath.Root, name));

    [Fact]
    public void Parent_LeavesRootAtRootAndRemovesLastSegment()
    {
        Assert.Equal(GpPath.Root, GpPath.Parent(GpPath.Root));
        Assert.Equal(@"gp:\GAME", GpPath.Parent(@"gp:\GAME\SUB"));
    }

    [Fact]
    public void RelativeAndAbsolute_RoundTrip()
    {
        var absolute = GpPath.Normalize(@"gp:\GAME\SUB\..\FILE");
        var relative = GpPath.ToRelative(absolute);

        Assert.Equal(@"GAME\FILE", relative);
        Assert.Equal(absolute, GpPath.ToAbsolute(relative));
        Assert.Equal("", GpPath.ToRelative(GpPath.Root));
        Assert.Equal(GpPath.Root, GpPath.ToAbsolute(""));
    }

    [Theory]
    [InlineData("gp:", true)]
    [InlineData(@"GP:\GAME", true)]
    [InlineData("gp:/GAME", true)]
    [InlineData(@"GP32:\GAME", false)]
    [InlineData("GAME", false)]
    [InlineData(null, false)]
    public void IsGpPath_UsesCaseInsensitiveGpPrefix(string? path, bool expected) =>
        Assert.Equal(expected, GpPath.IsGpPath(path));

    [Theory]
    [InlineData("", "GAME", "GAME")]
    [InlineData("GAME", "SUB", @"GAME\SUB")]
    public void Join_MatchesTreeWalker(string directory, string name, string expected)
    {
        Assert.Equal(expected, GpPath.Join(directory, name));
        Assert.Equal(expected, TreeWalker.Join(directory, name));
    }

    [Fact]
    public void SplitRelative_SplitsAtFinalSeparator()
    {
        Assert.Equal((@"A\B", "C"), GpPath.SplitRelative(@"A\B\C"));
        Assert.Equal(("", "C"), GpPath.SplitRelative("C"));
        Assert.Equal(("", ""), GpPath.SplitRelative(""));
    }

    [Fact]
    public void Normalize_IsIdempotentAndCombineParentRoundTrips()
    {
        string?[] paths = [null, "", "GAME", @"gp:\", @"GP:\GAME\", "gp:/GAME//SUB/", @"gp:\GAME\..", @"gp:\.."];
        string[] directories = [GpPath.Root, @"gp:\GAME", @"gp:\GAME\", "GAME", @"gp:\GAME\SUB"];

        foreach (var path in paths)
        {
            var normalized = GpPath.Normalize(path);
            Assert.Equal(normalized, GpPath.Normalize(normalized));
        }

        foreach (var directory in directories)
            foreach (var name in new[] { "NEW", "FILE.TXT" })
                Assert.Equal(GpPath.Normalize(directory), GpPath.Parent(GpPath.Combine(directory, name)));
    }

    [Fact]
    public void Normalize_IsIdempotentForDeterministicRandomPaths()
    {
        var random = new Random(0x32_20_26);
        string[] segments = ["A", "a", "B", ".", "..", "gp:", "é"];
        char[] separators = ['\\', '/', '/'];

        for (var sample = 0; sample < 500; sample++)
        {
            var path = string.Concat(Enumerable.Range(0, random.Next(0, 20))
                .Select(_ => segments[random.Next(segments.Length)] + separators[random.Next(separators.Length)]));
            var normalized = GpPath.Normalize(path);

            Assert.Equal(normalized, GpPath.Normalize(normalized));
        }
    }
}
