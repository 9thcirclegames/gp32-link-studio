using System.Text;
using System.Text.RegularExpressions;
using GP32.Link.Core.Protocol;
using Xunit;

namespace GP32.Link.Tests;

public sealed class RepoConsistencyTests
{
    private static readonly Regex SolutionProject = new(
        "(?m)^Project\\(\"[^\"]+\"\\)\\s*=\\s*\"[^\"]+\",\\s*\"(?<path>[^\"]+\\.csproj)\"",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    [Fact]
    public void EverySourceTestAndToolProjectIsInTheSolution()
    {
        var root = RepoFiles.Root;
        var solutionPath = Path.Combine(root, "GP32.Link.sln");
        var solution = File.ReadAllText(solutionPath);
        var listed = SolutionProject.Matches(solution)
            .Select(match => NormalizeRelativePath(match.Groups["path"].Value))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var directory in new[] { "src", "tests", "tools" })
        foreach (var projectPath in Directory.EnumerateFiles(Path.Combine(root, directory), "*.csproj", SearchOption.AllDirectories))
        {
            var relativePath = NormalizeRelativePath(Path.GetRelativePath(root, projectPath));
            Assert.True(listed.Contains(relativePath), $"Project is missing from {solutionPath}: {relativePath}");
        }
    }

    [Fact]
    public void ProjectFilesDoNotMentionLibusb()
    {
        var root = RepoFiles.Root;
        foreach (var directory in new[] { "src", "tests", "tools" })
        foreach (var projectPath in Directory.EnumerateFiles(Path.Combine(root, directory), "*.csproj", SearchOption.AllDirectories))
            Assert.False(File.ReadAllText(projectPath).Contains("libusb", StringComparison.OrdinalIgnoreCase),
                $"Project mentions libusb: {Path.GetRelativePath(root, projectPath)}");
    }

    [Fact]
    public void GitignoreCoversBuildOutputs()
    {
        var path = Path.Combine(RepoFiles.Root, ".gitignore");
        var entries = File.ReadAllLines(path).Select(line => line.Trim()).ToHashSet(StringComparer.Ordinal);

        foreach (var entry in new[] { "artifacts/", "bin/", "obj/" })
            Assert.True(entries.Contains(entry), $"Missing '{entry}' in {path}");
    }

    [Fact]
    public void WinUsbInfMatchesThePublicDeviceIdentityAndHasValidSectionReferences()
    {
        var path = Path.Combine(RepoFiles.Root, "driver", "GP32_WinUSB.inf");
        var bytes = File.ReadAllBytes(path);
        Assert.All(bytes, value => Assert.True(value <= 0x7F, $"Non-ASCII byte 0x{value:X2} in {path}"));

        var source = Encoding.ASCII.GetString(bytes);
        var version = Regex.Match(source, @"(?ims)^\s*\[Version\]\s*(?<body>.*?)(?=^\s*\[|\z)");
        Assert.True(version.Success, $"Version section not found in {path}");
        var versionBody = version.Groups["body"].Value;
        var className = Capture(versionBody, @"(?im)^\s*Class\s*=\s*(?<value>[^;\r\n]+)", path);
        var classGuid = Capture(versionBody, @"(?im)^\s*ClassGuid\s*=\s*(?<value>[^;\r\n]+)", path);
        Assert.True(className.Equals("USBDevice", StringComparison.Ordinal), $"Unexpected Class='{className}' in {path}");
        Assert.True(classGuid.Equals("{88BAE032-5A81-49F0-BC3D-A4FF138216D6}", StringComparison.OrdinalIgnoreCase),
            $"Unexpected ClassGuid='{classGuid}' in {path}");

        var compact = Regex.Replace(source, @"\s+", string.Empty).ToLowerInvariant();
        Assert.True(compact.Contains("include=winusb.inf", StringComparison.Ordinal), $"Missing Include=winusb.inf in {path}");
        Assert.True(compact.Contains("needs=winusb.nt", StringComparison.Ordinal), $"Missing Needs=WINUSB.NT in {path}");
        Assert.True(compact.Contains("needs=winusb.nt.services", StringComparison.Ordinal), $"Missing Needs=WINUSB.NT.Services in {path}");

        var hardwareId = Capture(source, @"(?im)^\s*%[^=]+%\s*=\s*[^,]+,\s*(?<value>USB\\[^,\s;]+)", path);
        Assert.True(string.Equals($"USB\\{Gp32UsbIdentity.HardwareId}", hardwareId, StringComparison.OrdinalIgnoreCase),
            $"Hardware ID '{hardwareId}' in {path} does not match Gp32UsbIdentity.HardwareId");

        var sections = Regex.Matches(source, @"(?m)^\s*\[(?<name>[^\]\r\n]+)\]\s*(?:;.*)?$")
            .Select(match => match.Groups["name"].Value.Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var references = FindLocalSectionReferences(source);
        foreach (var reference in references)
            Assert.True(sections.Contains(reference.Name), $"INF section '{reference.Name}' referenced at line {reference.Line} is missing from {path}");

        var neededSections = Regex.Matches(source, @"(?im)^\s*Needs\s*=\s*(?<value>[^;\r\n]+)")
            .SelectMany(match => match.Groups["value"].Value.Split(',').Select(value => value.Trim()));
        Assert.True(neededSections.Contains("WINUSB.NT", StringComparer.OrdinalIgnoreCase), $"Missing Needs=WINUSB.NT in {path}");
        Assert.True(neededSections.Contains("WINUSB.NT.Services", StringComparer.OrdinalIgnoreCase), $"Missing Needs=WINUSB.NT.Services in {path}");
    }

    [Fact]
    public void RelativeMarkdownLinksInReadmeAndDocsResolve()
    {
        var root = RepoFiles.Root;
        var markdownFiles = new[] { Path.Combine(root, "README.md") }
            .Concat(Directory.EnumerateFiles(Path.Combine(root, "docs"), "*.md", SearchOption.TopDirectoryOnly));
        var linkPattern = new Regex(@"!?\[[^\]]*\]\((?<target>[^)]+)\)", RegexOptions.CultureInvariant);

        foreach (var markdownPath in markdownFiles)
        foreach (Match match in linkPattern.Matches(File.ReadAllText(markdownPath)))
        {
            var target = match.Groups["target"].Value.Trim();
            if (target.StartsWith('<') && target.EndsWith('>'))
                target = target[1..^1];
            target = target.Split(' ', 2)[0].Trim('"', '\'');

            if (target.Length == 0 || target.StartsWith('#') || Uri.TryCreate(target, UriKind.Absolute, out _))
                continue;

            var suffix = target.IndexOfAny(new[] { '?', '#' });
            if (suffix >= 0)
                target = target[..suffix];
            if (target.Length == 0)
                continue;

            var decoded = Uri.UnescapeDataString(target);
            var resolved = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(markdownPath)!, decoded));
            Assert.True(File.Exists(resolved) || Directory.Exists(resolved),
                $"Broken Markdown link '{target}' in {Path.GetRelativePath(root, markdownPath)}");
        }
    }

    [Fact]
    public void ReadmeDoesNotContainObsoleteBuildOrUsbReferences()
    {
        var path = Path.Combine(RepoFiles.Root, "README.md");
        var source = File.ReadAllText(path);

        foreach (var obsolete in new[] { "cd modern", "net9.0", "LibUsbDotNet" })
            Assert.False(source.Contains(obsolete, StringComparison.OrdinalIgnoreCase), $"Obsolete reference '{obsolete}' remains in {path}");
    }

    private static string NormalizeRelativePath(string path) => path.Replace('\\', '/');

    private static string Capture(string source, string pattern, string path)
    {
        var match = Regex.Match(source, pattern, RegexOptions.CultureInvariant);
        Assert.True(match.Success, $"Required INF value not found in {path}: {pattern}");
        return match.Groups["value"].Value.Trim();
    }

    private static IEnumerable<(string Name, int Line)> FindLocalSectionReferences(string source)
    {
        var lines = source.Split('\n');
        var currentSection = string.Empty;
        var lineNumber = 0;
        var localReference = new Regex(@"(?i)^\s*(?:AddReg|CopyFiles|DelFiles|DelReg|BitReg|UpdateInis|UpdateIniFields|Ini2Reg|RegisterDlls|ProfileItems|RenFiles)\s*=\s*(?<value>[^;]+)", RegexOptions.CultureInvariant);
        var modelReference = new Regex(@"^\s*%[^=]+%\s*=\s*(?<name>[^,\s]+)", RegexOptions.CultureInvariant);
        var manufacturerReference = new Regex(@"^\s*%[^=]+%\s*=\s*(?<base>[^,\s]+)\s*,\s*(?<platform>[^,\s]+)", RegexOptions.CultureInvariant);

        foreach (var rawLine in lines)
        {
            lineNumber++;
            var line = rawLine.TrimEnd('\r');
            var section = Regex.Match(line, @"^\s*\[(?<name>[^\]]+)\]");
            if (section.Success)
            {
                currentSection = section.Groups["name"].Value.Trim();
                continue;
            }

            if (currentSection.Equals("Manufacturer", StringComparison.OrdinalIgnoreCase))
            {
                var match = manufacturerReference.Match(line);
                if (match.Success)
                    yield return ($"{match.Groups["base"].Value}.{match.Groups["platform"].Value}", lineNumber);
            }
            else if (currentSection.StartsWith("Standard.", StringComparison.OrdinalIgnoreCase))
            {
                var match = modelReference.Match(line);
                if (match.Success)
                    yield return (match.Groups["name"].Value, lineNumber);
            }

            var directive = localReference.Match(line);
            if (!directive.Success)
                continue;

            foreach (var reference in directive.Groups["value"].Value.Split(','))
            {
                var name = reference.Trim().TrimStart('!');
                if (name.Length > 0)
                    yield return (name, lineNumber);
            }
        }
    }
}
