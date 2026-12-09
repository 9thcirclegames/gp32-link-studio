using System.Security.Cryptography;
using System.Text;
using GP32.Link.Core.Fxe;
using Xunit;

namespace GP32.Link.Tests;

public sealed class FxeHeaderCacheIdentityTests
{
    [Fact]
    public void SamePathAndSizeOnDifferentCards_IsAMiss()
    {
        using var dir = new TemporaryDirectory();
        var firstCard = new FxeHeaderCache(dir.Path, "card-one");
        var secondCard = new FxeHeaderCache(dir.Path, "card-two");
        Assert.True(firstCard.Store(@"gp:\GAME\DEMO.FXE", 10, Header));

        Assert.False(secondCard.TryGet(@"gp:\GAME\DEMO.FXE", 10, out _));
    }

    [Fact]
    public void SamePathAndSizeOnSameCard_IsAHit()
    {
        using var dir = new TemporaryDirectory();
        var first = new FxeHeaderCache(dir.Path, "same-card");
        var second = new FxeHeaderCache(dir.Path, "same-card");
        Assert.True(first.Store(@"gp:\GAME\DEMO.FXE", 10, Header));

        Assert.True(second.TryGet(@"gp:\GAME\DEMO.FXE", 10, out _));
    }

    [Fact]
    public void CardKey_IsA32CharacterUppercaseHexHash()
    {
        var key = FxeHeaderCache.CardKey("serial-123", 32_000);

        Assert.Matches("^[0-9A-F]{32}$", key);
    }

    [Fact]
    public void CardKey_DiffersForAnotherSmcIdOrCapacity()
    {
        Assert.NotEqual(FxeHeaderCache.CardKey("serial-one", 32_000), FxeHeaderCache.CardKey("serial-two", 32_000));
        Assert.NotEqual(FxeHeaderCache.CardKey("serial-one", 32_000), FxeHeaderCache.CardKey("serial-one", 64_000));
    }

    [Fact]
    public void CardKey_UnknownIdsFallBackToCapacityOnly_AndDoesNotExposeIdText()
    {
        var capacityOnly = FxeHeaderCache.CardKey(null, 32_000);

        Assert.Equal(capacityOnly, FxeHeaderCache.CardKey("", 32_000));
        Assert.Equal(capacityOnly, FxeHeaderCache.CardKey("00000000", 32_000));
        Assert.Equal(capacityOnly, FxeHeaderCache.CardKey("FfFf", 32_000));
        Assert.DoesNotContain("serial-secret", FxeHeaderCache.CardKey("serial-secret", 32_000));
    }

    [Fact]
    public void EntryName_IsHashedAndDoesNotContainTheGpPath()
    {
        using var dir = new TemporaryDirectory();
        var cache = new FxeHeaderCache(dir.Path, "card-key");
        Assert.True(cache.Store(@"gp:\PRIVATE\MYGAME.FXE", 10, Header));

        var entryName = Assert.Single(Directory.GetFiles(dir.Path, "*.hdr")).Split(Path.DirectorySeparatorChar).Last();
        Assert.Matches("^h2-[0-9A-F]{32}\\.hdr$", entryName);
        Assert.DoesNotContain("PRIVATE", entryName);
        Assert.DoesNotContain("MYGAME", entryName);
    }

    [Fact]
    public void Prune_RemovesLegacyEntry_ButPreservesOtherFiles()
    {
        using var dir = new TemporaryDirectory();
        const string gpPath = @"gp:\DEMO.FXE";
        const long size = 10;
        var legacyText = $"{gpPath.Replace('/', '\\').ToUpperInvariant()}|{size}";
        var legacyHash = SHA256.HashData(Encoding.UTF8.GetBytes(legacyText));
        var legacyName = Convert.ToHexString(legacyHash, 0, 16).ToLowerInvariant() + ".hdr";
        var legacyFile = Path.Combine(dir.Path, legacyName);
        File.WriteAllBytes(legacyFile, Header);
        var notes = Path.Combine(dir.Path, "notes.txt");
        File.WriteAllText(notes, "keep");
        var cache = new FxeHeaderCache(dir.Path);

        Assert.False(cache.TryGet(gpPath, size, out _));
        Assert.Equal(1, cache.Prune());

        Assert.False(File.Exists(legacyFile));
        Assert.Equal("keep", File.ReadAllText(notes));
    }

    [Fact]
    public void Prune_RemovesOldestEntriesUntilCountIsWithinLimit()
    {
        using var dir = new TemporaryDirectory();
        var cache = new FxeHeaderCache(dir.Path);
        var now = DateTime.UtcNow;
        var paths = Enumerable.Range(0, 6).Select(i => $@"gp:\GAME\{i}.FXE").ToArray();
        foreach (var path in paths)
            Assert.True(cache.Store(path, 10, Header));
        var entries = Directory.GetFiles(dir.Path, "*.hdr");
        for (var i = 0; i < entries.Length; i++)
            File.SetLastWriteTimeUtc(entries[i], now.AddDays(-(i + 1)));
        var oldest = entries.OrderBy(File.GetLastWriteTimeUtc).Take(2).ToArray();

        Assert.Equal(2, cache.Prune(4, TimeSpan.FromDays(365)));

        Assert.All(oldest, entry => Assert.False(File.Exists(entry)));
        Assert.Equal(4, Directory.GetFiles(dir.Path, "*.hdr").Length);
    }

    [Fact]
    public void Prune_RemovesEntriesOlderThanMaxAge()
    {
        using var dir = new TemporaryDirectory();
        var cache = new FxeHeaderCache(dir.Path);
        Assert.True(cache.Store(@"gp:\OLD.FXE", 10, Header));
        var entry = Assert.Single(Directory.GetFiles(dir.Path, "*.hdr"));
        File.SetLastWriteTimeUtc(entry, DateTime.UtcNow.AddDays(-200));

        Assert.Equal(1, cache.Prune(2_000, TimeSpan.FromDays(180)));

        Assert.Empty(Directory.GetFiles(dir.Path, "*.hdr"));
    }

    [Fact]
    public void Prune_RemovesTemporaryFilesOlderThanAnHourOnly()
    {
        using var dir = new TemporaryDirectory();
        var stale = Path.Combine(dir.Path, "stale.tmp");
        var fresh = Path.Combine(dir.Path, "fresh.tmp");
        File.WriteAllText(stale, "stale");
        File.WriteAllText(fresh, "fresh");
        File.SetLastWriteTimeUtc(stale, DateTime.UtcNow.AddHours(-2));
        File.SetLastWriteTimeUtc(fresh, DateTime.UtcNow);

        Assert.Equal(1, new FxeHeaderCache(dir.Path).Prune());

        Assert.False(File.Exists(stale));
        Assert.True(File.Exists(fresh));
    }

    [Fact]
    public void Prune_MissingDirectoryReturnsZero()
    {
        using var dir = new TemporaryDirectory();

        Assert.Equal(0, new FxeHeaderCache(Path.Combine(dir.Path, "missing")).Prune());
    }

    [Fact]
    public void Store_WhenDirectoryPathIsBlockedByAFile_ReturnsFalse()
    {
        using var dir = new TemporaryDirectory();
        var blocker = Path.Combine(dir.Path, "not-a-directory");
        File.WriteAllText(blocker, "blocker");

        Assert.False(new FxeHeaderCache(blocker).Store(@"gp:\GAME.FXE", 10, Header));
    }

    private static byte[] Header
    {
        get
        {
            var header = new byte[FxeLayout.HeaderSize];
            "fxe "u8.CopyTo(header);
            return header;
        }
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "gp32-fxe-cache-tests", Guid.NewGuid().ToString("N"));

        public TemporaryDirectory() => Directory.CreateDirectory(Path);

        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
