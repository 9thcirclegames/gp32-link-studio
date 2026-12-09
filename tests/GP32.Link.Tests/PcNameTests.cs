using GP32.Link.Core.Sync;
using Xunit;

namespace GP32.Link.Tests;

public static class PcNameCases
{
    public static readonly string[] Invalid =
    [
        "CON", "con", "PRN", "AUX", "NUL", "COM1", "COM9", "LPT1", "LPT9", "COM¹", "LPT³",
        "CON.TXT", "nul.tar.gz", "Aux.Txt", "CON .txt",
        "A?B", "A*B", "A<B", "A>B", "A\"B", "A|B", "A:B", "A\\B", "A/B", "A\u0001B",
        "", ".", "..", "name.", "name ", "a.b."
    ];

    public static readonly string[] Valid =
    [
        "COM0", "COM10", "CONSOLE", "NULL.TXT", "COMX", "CON1", "AUXILIARY", "A B", ".hidden",
        "DONKEY~1.7Z", "GAME.FXE", "café"
    ];
}

public class PcNameTests
{
    public static IEnumerable<object[]> InvalidNames => PcNameCases.Invalid.Select(name => new object[] { name });
    public static IEnumerable<object[]> ValidNames => PcNameCases.Valid.Select(name => new object[] { name });

    [Theory]
    [MemberData(nameof(InvalidNames))]
    public void InvalidPcNamesAreRejected(string name) =>
        Assert.False(Gp32Names.IsValidOnPc(name), $"Expected false, got true for '{name}'.");

    [Theory]
    [MemberData(nameof(ValidNames))]
    public void ValidPcNamesAreAccepted(string name) =>
        Assert.True(Gp32Names.IsValidOnPc(name), $"Expected true, got false for '{name}'.");
}
