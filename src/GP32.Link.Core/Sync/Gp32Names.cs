namespace GP32.Link.Core.Sync;

/// <summary>Naming rules of the SMC and of the PC.</summary>
public static class Gp32Names
{
    /// <summary>The path travels as "gp:\" + path + "\" in one 256-byte packet that also carries a length byte.</summary>
    public const int MaxRelativePathLength = 245;
    public const int MaxUniqueNameAttempts = 20;
    public const string DefaultNewFolderName = "NEWDIR";

    private const string AllowedSymbols = "!#$%&'()-@^_`{}~";
    private static readonly HashSet<string> ReservedPcNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
        "COM¹", "COM²", "COM³", "LPT¹", "LPT²", "LPT³",
    };

    /// <summary>Whether <paramref name="name"/> is a single filename segment valid on Windows and other PC platforms.</summary>
    public static bool IsValidOnPc(string name)
    {
        if (string.IsNullOrEmpty(name) || name is "." or "..")
            return false;
        if (name.EndsWith('.') || name.EndsWith(' '))
            return false;
        if (name.Any(c => c < 0x20 || "<>:\"/\\|?*".Contains(c)))
            return false;

        var dot = name.IndexOf('.');
        var stem = dot < 0 ? name : name[..dot];
        return !ReservedPcNames.Contains(stem.TrimEnd(' '));
    }

    /// <summary>Files: 1-8 characters, optionally a dot and 1-3 characters. Folders: 1-8 characters, no dot.</summary>
    public static bool IsValid83(string name, bool isDirectory)
    {
        if (string.IsNullOrEmpty(name))
            return false;

        var dot = name.IndexOf('.');
        if (dot >= 0 && (isDirectory || dot != name.LastIndexOf('.')))
            return false;

        var stem = dot < 0 ? name : name[..dot];
        var extension = dot < 0 ? "" : name[(dot + 1)..];
        if (stem.Length is < 1 or > 8 || extension.Length > 3 || (dot >= 0 && extension.Length == 0))
            return false;

        return stem.All(IsAllowed) && extension.All(IsAllowed);
    }

    /// <summary>Converts a filename to a valid GP32 8.3 name.</summary>
    /// <remarks>Already-valid names, including dotless names such as README, are returned unchanged rather than receiving random digits.</remarks>
    public static string ToValid83(string name, Func<int>? nextDigit = null)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (IsValid83(name, isDirectory: false))
            return name;

        var dot = name.LastIndexOf('.');
        var stem = dot >= 0 ? name[..dot] : name;
        var extension = dot >= 0 ? name[(dot + 1)..] : string.Empty;

        var stemChars = stem.ToCharArray();
        for (var i = 0; i < stemChars.Length; i++)
            if (!IsAllowed(stemChars[i]))
                stemChars[i] = '_';
        stem = new string(stemChars);
        if (stem.Length == 0)
            stem = "_";

        var extensionChars = extension[..Math.Min(3, extension.Length)].ToCharArray();
        for (var i = 0; i < extensionChars.Length; i++)
            if (!IsAllowed(extensionChars[i]))
                extensionChars[i] = '_';
        extension = new string(extensionChars);

        if (stem.Length > 8)
        {
            nextDigit ??= () => Random.Shared.Next(10);
            var firstDigit = nextDigit();
            if (firstDigit is < 0 or > 9)
                throw new ArgumentOutOfRangeException(nameof(nextDigit), firstDigit, "The digit source must return a value from 0 through 9.");
            var secondDigit = nextDigit();
            if (secondDigit is < 0 or > 9)
                throw new ArgumentOutOfRangeException(nameof(nextDigit), secondDigit, "The digit source must return a value from 0 through 9.");

            var shortenedStem = new char[8];
            stem.CopyTo(0, shortenedStem, 0, 6);
            shortenedStem[6] = (char)('0' + firstDigit);
            shortenedStem[7] = (char)('0' + secondDigit);
            stem = new string(shortenedStem);
        }

        return extension.Length == 0 ? stem : $"{stem}.{extension}";
    }

    /// <summary>Converts a name to a unique 8.3 name, adding the result to <paramref name="used"/>.</summary>
    /// <remarks>Pass a set with an OrdinalIgnoreCase comparer for GP32 name semantics.</remarks>
    public static string? ToUnique83(string name, ISet<string> used, Func<int>? nextDigit = null)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(used);

        if (IsValid83(name, isDirectory: false))
            return used.Add(name) ? name : null;

        for (var attempt = 0; attempt < MaxUniqueNameAttempts; attempt++)
        {
            var candidate = ToValid83(name, nextDigit);
            if (used.Add(candidate))
                return candidate;
        }

        return null;
    }

    public static bool IsWithinPathLimit(string relativePath) => relativePath.Length <= MaxRelativePathLength;

    private static bool IsAllowed(char c) =>
        c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' || AllowedSymbols.Contains(c);
}
