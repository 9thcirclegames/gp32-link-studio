using GP32.Link.Core.Sync;
using Xunit;

namespace GP32.Link.Tests;

public sealed class ConvertTo83Tests
{
    [Theory]
    [InlineData("README")]
    [InlineData("a.b")]
    [InlineData("DONKEY~1.7Z")]
    [InlineData("lower.txt")]
    public void ToValid83_LeavesValidNamesUnchanged(string name)
    {
        Assert.Equal(name, Gp32Names.ToValid83(name, () => throw new InvalidOperationException()));
    }

    [Theory]
    [InlineData("abc.html", "abc.htm")]
    [InlineData("é.txt", "_.txt")]
    [InlineData("日本語.txt", "___.txt")]
    [InlineData("a b.txt", "a_b.txt")]
    [InlineData("a.b.c", "a_b.c")]
    [InlineData(".gitignore", "_.git")]
    public void ToValid83_ReplacesInvalidCharactersAndTruncatesExtension(string name, string expected)
    {
        var converted = Gp32Names.ToValid83(name);

        Assert.Equal(expected, converted);
        Assert.True(Gp32Names.IsValid83(converted, isDirectory: false));
    }

    [Fact]
    public void ToValid83_UsesTwoProvidedDigitsForLongStem()
    {
        Assert.Equal("verylo77.txt", Gp32Names.ToValid83("verylongname.txt", () => 7));
    }

    [Fact]
    public void ToValid83_ConsumesDigitsInOrder()
    {
        var digits = new Queue<int>([3, 5]);

        Assert.Equal("verylo35.txt", Gp32Names.ToValid83("verylongname.txt", () => digits.Dequeue()));
    }

    [Theory]
    [InlineData(10)]
    [InlineData(-1)]
    public void ToValid83_RejectsDigitsOutsideRange(int digit)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Gp32Names.ToValid83("verylongname.txt", () => digit));
    }

    [Fact]
    public void ToValid83_RejectsNull()
    {
        Assert.Throws<ArgumentNullException>(() => Gp32Names.ToValid83(null!));
    }

    [Fact]
    public void ToValid83_ConvertsEmptyNameToValidName()
    {
        Assert.Equal("_", Gp32Names.ToValid83(string.Empty));
    }

    [Fact]
    public void ToValid83_AlwaysReturnsValidDeterministicNamesForRandomInputs()
    {
        const string alphabet = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789 !#$%&'()-@^_`{}~./\\\0\n\té日本語🙂";
        var random = new Random(8403);

        for (var iteration = 0; iteration < 4000; iteration++)
        {
            var chars = new char[random.Next(0, 50)];
            for (var i = 0; i < chars.Length; i++)
                chars[i] = alphabet[random.Next(alphabet.Length)];
            var input = new string(chars);

            var converted = Gp32Names.ToValid83(input, CreateDigitSource());

            Assert.True(Gp32Names.IsValid83(converted, isDirectory: false), $"Invalid conversion for {input}");
            Assert.True(converted.Length <= 12, $"Oversized conversion for {input}");
            Assert.Equal(converted, Gp32Names.ToValid83(input, CreateDigitSource()));
        }
    }

    private static Func<int> CreateDigitSource()
    {
        var next = 0;
        return () => next++ % 10;
    }
}
