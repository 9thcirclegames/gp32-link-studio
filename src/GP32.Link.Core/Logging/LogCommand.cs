namespace GP32.Link.Core.Logging;

public enum LogCommand
{
    Ls,
    Get,
    Put,
    Rm,
    Rmdir,
    Mkdir,
    Info,
    Ids,
    EndLink,
    Run,
    FxeEdit,
    Sync,
    Upload,
    Download,
}

public static class LogCommandNames
{
    public static string Wire(LogCommand command) => command switch
    {
        LogCommand.Ls => "ls",
        LogCommand.Get => "get",
        LogCommand.Put => "put",
        LogCommand.Rm => "rm",
        LogCommand.Rmdir => "rmdir",
        LogCommand.Mkdir => "mkdir",
        LogCommand.Info => "info",
        LogCommand.Ids => "ids",
        LogCommand.EndLink => "end-link",
        LogCommand.Run => "run",
        LogCommand.FxeEdit => "fxe-edit",
        LogCommand.Sync => "sync",
        LogCommand.Upload => "upload",
        LogCommand.Download => "download",
        _ => throw new ArgumentOutOfRangeException(nameof(command), command, "Unknown log command."),
    };
}

public readonly record struct LogOutcome
{
    private readonly string? _wireText;

    private LogOutcome(string wireText) => _wireText = wireText;

    public static LogOutcome Ok(string? detail = null) =>
        new(detail is null ? "ok" : $"ok {detail}");

    public static LogOutcome Incomplete(string detail)
    {
        ArgumentNullException.ThrowIfNull(detail);
        return new LogOutcome($"incomplete {detail}");
    }

    public static LogOutcome Error(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return new LogOutcome($"error: {message}");
    }

    public string WireText => _wireText ?? "ok";
    public override string ToString() => WireText;
}

public sealed record TransferLogEntry(
    DateTimeOffset Time,
    LogCommand Command,
    string Path,
    long Bytes,
    LogOutcome Outcome,
    TimeSpan Duration);
