using System.Runtime.CompilerServices;

namespace GP32.Link.Tests;

internal static class RepoFiles
{
    private static readonly string RootPath = FindRoot(SourcePath());

    public static string Root => RootPath;

    public static string SourceRoot => Path.Combine(RootPath, "src");

    private static string SourcePath([CallerFilePath] string path = "") => path;

    private static string FindRoot(string sourcePath)
    {
        var directory = new DirectoryInfo(Path.GetDirectoryName(sourcePath)!);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "GP32.Link.sln")))
                return directory.FullName;
            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException($"Could not find GP32.Link.sln above {sourcePath}.");
    }
}
