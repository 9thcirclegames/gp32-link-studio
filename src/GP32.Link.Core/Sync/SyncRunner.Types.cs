namespace GP32.Link.Core.Sync;

public enum ConflictChoice
{
    /// <summary>The PC version wins and replaces the SMC one.</summary>
    UsePc,

    /// <summary>The SMC version wins and replaces the PC one.</summary>
    UseSmc,

    Skip,

    /// <summary>Stop the whole job.</summary>
    Cancel,
}

/// <param name="ApplyToRest">Apply <paramref name="Choice"/> to every conflict still to come, without asking again.</param>
public sealed record ConflictAnswer(ConflictChoice Choice, bool ApplyToRest = false);

/// <param name="Remaining">Conflicts still to come after this one; the "apply to the next files" box only makes sense when this is above zero.</param>
public sealed record ConflictInfo(ConflictStep Step, int Remaining);

public interface IConflictResolver
{
    Task<ConflictAnswer> ResolveAsync(ConflictInfo conflict, CancellationToken ct);
}

public enum SyncEventKind
{
    MadeDirectory,
    Copied,
    Overwritten,
    Skipped,
    Ignored,
    Deleted,
    DeletedDirectory,

    /// <summary>The step failed and nothing was lost; the job continues.</summary>
    Failed,

    /// <summary>The old file was removed from the SMC and the new one could not be written: it is gone.</summary>
    Lost,
}

/// <summary>Skip is set only for Skipped events, Ignore only for Ignored, Failure only for some Failed events, and Detail only for Failed and Lost events.</summary>
/// <param name="Detail">Failure text only; English diagnostic text.</param>
/// <param name="Side">The side that was changed (the target of a copy), when the event changes one.</param>
public sealed record SyncEvent(
    SyncEventKind Kind, string Path, string? Detail = null, long Bytes = 0, Side? Side = null,
    SkipReason? Skip = null, IgnoreReason? Ignore = null, FailureReason? Failure = null);

public enum FailureReason { ParentFolderFailed, NotEnoughSpace, TargetProtected }

/// <param name="Index">Zero-based position of the current step.</param>
/// <param name="FileBytes">Bytes moved so far for the current file (0 for steps with no data).</param>
/// <param name="FileTotal">Size of the current file (0 for steps with no data).</param>
public sealed record SyncProgress(int Index, int Total, string Path, long FileBytes, long FileTotal)
{
    public double Fraction
    {
        get
        {
            if (Total == 0)
                return 1;
            var inFile = FileTotal > 0 ? Math.Min(1.0, (double)FileBytes / FileTotal) : 0;
            return Math.Min(1.0, (Index + inFile) / Total);
        }
    }
}

public sealed class SyncReport
{
    public int MadeDirectories { get; internal set; }
    public int Copied { get; internal set; }
    public int Overwritten { get; internal set; }
    public int Skipped { get; internal set; }
    public int Ignored { get; internal set; }
    public int DeletedFiles { get; internal set; }
    public int DeletedDirectories { get; internal set; }
    public long BytesCopied { get; internal set; }
    public List<SyncEvent> Failures { get; } = [];
    public List<SyncEvent> Lost { get; } = [];
    public bool Cancelled { get; internal set; }

    /// <summary>Set when a fatal link error or a failed conflict prompt stopped the job; the text is the error message.</summary>
    public string? Aborted { get; internal set; }

    public bool Completed => !Cancelled && Aborted is null;

    public bool IsClean => Completed && Failures.Count == 0 && Lost.Count == 0;
}
