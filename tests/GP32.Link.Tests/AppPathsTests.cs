using GP32.Link.Core;
using Xunit;

namespace GP32.Link.Tests;

public sealed class AppPathsTests
{
    [Fact]
    public void Properties_KeepTheExistingAppDataLayout()
    {
        using var temp = new TempDir();
        var paths = new AppPaths(temp.Root);

        Assert.Equal(temp.Root, paths.Root);
        Assert.Equal(Path.Combine(temp.Root, "logs"), paths.Logs);
        Assert.Equal(Path.Combine(temp.Root, "logs", "transfers.log"), paths.TransferLog);
        Assert.Equal(Path.Combine(temp.Root, "logs", "transfers-debug.log"), paths.TransferDebugLog);
        Assert.Equal(Path.Combine(temp.Root, "logs", "crash.log"), paths.CrashLog);
        Assert.Equal(Path.Combine(temp.Root, "settings"), paths.Settings);
        Assert.Equal(Path.Combine(temp.Root, "settings", "ui-columns.json"), paths.UiColumnsFile);
        Assert.Equal(Path.Combine(temp.Root, "settings", "language.json"), paths.LanguageFile);
        Assert.Equal(Path.Combine(temp.Root, "cache"), paths.Cache);
        Assert.Equal(Path.Combine(temp.Root, "cache", "fxe-headers"), paths.FxeHeaderCache);
        Assert.Equal(Path.Combine(temp.Root, "cache", "fxe-tmp"), paths.FxeTemp);
        Assert.Equal(Path.Combine(temp.Root, "assets"), paths.Assets);
        Assert.Equal(Path.Combine(temp.Root, "assets", "mime-probes"), paths.MimeProbes);
        Assert.Equal(Path.Combine(temp.Root, "backups", "fxe"), paths.FxeBackups);
    }

    [Fact]
    public void EnsureCreated_IsIdempotentAndCreatesEveryDirectory()
    {
        using var temp = new TempDir();
        var paths = new AppPaths(Path.Combine(temp.Root, "app"));

        paths.EnsureCreated();
        paths.EnsureCreated();

        Assert.All(new[]
        {
            paths.Root, paths.Logs, paths.Settings, paths.Cache, paths.FxeHeaderCache, paths.FxeTemp,
            paths.Assets, paths.MimeProbes, paths.FxeBackups
        }, path => Assert.True(Directory.Exists(path), path));
    }

    [Fact]
    public void Default_IsUnderTheNamedAppDataFolder()
    {
        Assert.Equal("GP32.Link.WinUI", Path.GetFileName(AppPaths.Default.Root));
    }
}
