namespace GP32.Link.Core;

public sealed class AppPaths
{
    public AppPaths(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        Root = root;
        Logs = Path.Combine(root, "logs");
        TransferLog = Path.Combine(Logs, "transfers.log");
        TransferDebugLog = Path.Combine(Logs, "transfers-debug.log");
        CrashLog = Path.Combine(Logs, "crash.log");
        Settings = Path.Combine(root, "settings");
        UiColumnsFile = Path.Combine(Settings, "ui-columns.json");
        LanguageFile = Path.Combine(Settings, "language.json");
        Cache = Path.Combine(root, "cache");
        FxeHeaderCache = Path.Combine(Cache, "fxe-headers");
        FxeTemp = Path.Combine(Cache, "fxe-tmp");
        Assets = Path.Combine(root, "assets");
        MimeProbes = Path.Combine(Assets, "mime-probes");
        FxeBackups = Path.Combine(root, "backups", "fxe");
    }

    public static AppPaths Default { get; } = CreateDefault();

    public string Root { get; }
    public string Logs { get; }
    public string TransferLog { get; }
    public string TransferDebugLog { get; }
    public string CrashLog { get; }
    public string Settings { get; }
    public string UiColumnsFile { get; }
    public string LanguageFile { get; }
    public string Cache { get; }
    public string FxeHeaderCache { get; }
    public string FxeTemp { get; }
    public string Assets { get; }
    public string MimeProbes { get; }
    public string FxeBackups { get; }

    public void EnsureCreated()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(Logs);
        Directory.CreateDirectory(Settings);
        Directory.CreateDirectory(FxeHeaderCache);
        Directory.CreateDirectory(FxeTemp);
        Directory.CreateDirectory(MimeProbes);
        Directory.CreateDirectory(FxeBackups);
    }

    private static AppPaths CreateDefault()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var basePath = string.IsNullOrWhiteSpace(localAppData) ? Path.GetTempPath() : localAppData;
        return new AppPaths(Path.Combine(basePath, "GP32.Link.WinUI"));
    }
}
