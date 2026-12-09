using GP32.Link.Core.Sync;
using Xunit;

namespace GP32.Link.Tests;

public class SyncFolderCheckTests
{
    private static string Make(TempDir dir, string name, params string[] folders)
    {
        var path = Path.Combine(dir.Root, name);
        Directory.CreateDirectory(path);
        foreach (var f in folders)
            Directory.CreateDirectory(Path.Combine(path, f));
        return path;
    }

    [Fact]
    public void EmptyFolder_IsValid()
    {
        using var dir = new TempDir();
        var result = SyncFolderCheck.Evaluate(Make(dir, "smc"));
        Assert.True(result.IsValid);
        Assert.True(result.IsEmpty);
    }

    [Fact]
    public void FolderWithOnlyHiddenEntries_CountsAsEmpty()
    {
        using var dir = new TempDir();
        var path = Make(dir, "smc");
        var hiddenFile = Path.Combine(path, ".DS_Store");
        File.WriteAllText(hiddenFile, "x");
        File.SetAttributes(hiddenFile, File.GetAttributes(hiddenFile) | FileAttributes.Hidden);
        Assert.True(SyncFolderCheck.Evaluate(path).IsEmpty);
    }

    [Fact]
    public void FolderWithTheFourFolders_IsValid_WhateverTheCaseAndOtherContent()
    {
        using var dir = new TempDir();
        var path = Make(dir, "smc", "game", "GPETC", "Gpmm", "GPSYS", "MP3");
        File.WriteAllText(Path.Combine(path, "readme.txt"), "x");

        var result = SyncFolderCheck.Evaluate(path);

        Assert.True(result.IsValid);
        Assert.False(result.IsEmpty);
    }

    [Fact]
    public void MissingFolders_AreListedInCanonicalSpelling()
    {
        using var dir = new TempDir();
        var result = SyncFolderCheck.Evaluate(Make(dir, "smc", "GAME", "GPMM", "OTHER"));

        Assert.Equal(SyncFolderStatus.MissingFolders, result.Status);
        Assert.Equal(["GPETC", "GPSYS"], result.Missing);
    }

    [Fact]
    public void AFileNamedLikeARequiredFolder_DoesNotCount()
    {
        using var dir = new TempDir();
        var path = Make(dir, "smc", "GPETC", "GPMM", "GPSYS");
        File.WriteAllText(Path.Combine(path, "GAME"), "x");

        Assert.Equal(["GAME"], SyncFolderCheck.Evaluate(path).Missing);
    }

    [Fact]
    public void MissingPath_AndFilePath_AreNotFolders()
    {
        using var dir = new TempDir();
        var file = dir.Write("a.txt", [1]);

        Assert.Equal(SyncFolderStatus.NotFound, SyncFolderCheck.Evaluate(Path.Combine(dir.Root, "nope")).Status);
        Assert.Equal(SyncFolderStatus.NotFound, SyncFolderCheck.Evaluate("").Status);
        Assert.Equal(SyncFolderStatus.NotAFolder, SyncFolderCheck.Evaluate(file).Status);
    }
}
