namespace GP32.Link.Core.Logging;

public static class LogLimits
{
    public const long TransferLogMaxBytes = 1024 * 1024;
    public const int TransferLogArchives = 3;
    public const long TransferDebugLogMaxBytes = 2 * 1024 * 1024;
    public const int TransferDebugLogArchives = 2;
    public const int PreviewMaxLines = 200;
    public const long PreviewMaxBytes = 256 * 1024;
}
