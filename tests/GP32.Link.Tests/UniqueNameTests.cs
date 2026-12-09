using GP32.Link.Core.Sync;
using Xunit;

namespace GP32.Link.Tests;

public class UniqueNameTests
{
    [Fact]
    public void ToUnique83_RetriesCollisionAndAddsSuccessfulName()
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ABCDEF12.TXT" };
        var digits = new[] { 1, 2, 3, 4 };
        var digitCalls = 0;

        var result = Gp32Names.ToUnique83("ABCDEFGHXYZ.TXT", used, () => digits[digitCalls++]);

        Assert.Equal("ABCDEF34.TXT", result);
        Assert.Equal(4, digitCalls);
        Assert.Contains("ABCDEF34.TXT", used);
    }

    [Fact]
    public void ToUnique83_StopsAfterMaximumAttempts()
    {
        var digits = Enumerable.Range(0, Gp32Names.MaxUniqueNameAttempts)
            .SelectMany(attempt => new[] { attempt / 10, attempt % 10 })
            .ToArray();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var attempt = 0; attempt < Gp32Names.MaxUniqueNameAttempts; attempt++)
            used.Add($"ABCDEF{attempt / 10}{attempt % 10}.TXT");

        var digitCalls = 0;
        var result = Gp32Names.ToUnique83("ABCDEFGHXYZ.TXT", used, () => digits[digitCalls++]);

        Assert.Null(result);
        Assert.Equal(Gp32Names.MaxUniqueNameAttempts * 2, digitCalls);
    }

    [Fact]
    public void ToUnique83_ValidCollisionReturnsNullWithoutDrawingDigits()
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "README" };
        var digitCalls = 0;

        var result = Gp32Names.ToUnique83("README", used, () =>
        {
            digitCalls++;
            return 0;
        });

        Assert.Null(result);
        Assert.Equal(0, digitCalls);
    }

    [Fact]
    public void ToUnique83_AddsValidNonCollidingName()
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var result = Gp32Names.ToUnique83("NEWDIR", used);

        Assert.Equal("NEWDIR", result);
        Assert.Contains("NEWDIR", used);
    }

    [Fact]
    public void DefaultNewFolderName_IsAValidDirectory()
    {
        Assert.Equal("NEWDIR", Gp32Names.DefaultNewFolderName);
        Assert.True(Gp32Names.IsValid83(Gp32Names.DefaultNewFolderName, isDirectory: true));
    }
}
