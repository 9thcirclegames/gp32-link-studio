using System.Collections.ObjectModel;

namespace GP32.Link.Core.Sync;

public enum SyncMode
{
    /// <summary>Copies what is missing to both sides; files on both sides are decided by the user. Never deletes.</summary>
    Union,

    /// <summary>Makes the PC folder identical to the SMC: copies, overwrites and deletes extras on the PC.</summary>
    MirrorToPc,

    /// <summary>Makes the SMC identical to the PC folder: copies, overwrites and deletes extras on the SMC.</summary>
    MirrorToSmc,
}

public enum SyncDirection { PcToSmc, SmcToPc }

/// <param name="SkipSameSize">A file present on both sides with the same size is left alone instead of asked about.</param>
public sealed record SyncOptions(bool SkipSameSize = false);

public enum IgnoreReason
{
    /// <summary>The name is not a valid 8.3 name, so the SMC could not hold it (and a made-up name would differ at every run).</summary>
    NotDos83,
    NotValidOnPc,
    CaseCollision,
    PathTooLong,

    /// <summary>A file on one side and a folder on the other.</summary>
    TypeMismatch,
}

public enum SkipReason { SameSize, Kept }

public enum SyncPlanProblem
{
    /// <summary>The source has no file the other side could receive.</summary>
    SourceEmpty,
}

public sealed class SyncPlanException(SyncPlanProblem problem) : Exception($"The plan is refused: {problem}.")
{
    public SyncPlanProblem Problem { get; } = problem;
}

/// <summary>One thing to do. <see cref="Path"/> is the path on the side being changed (or, for a conflict, the one shown to the user).</summary>
public abstract record SyncStep(string Path);

public sealed record MakeDirectoryStep(string Path, Side On) : SyncStep(Path);

/// <param name="Files">Files removed by this step (1 for a file, the files inside for a recursive folder).</param>
/// <param name="Directories">Folders removed by this step, the folder itself included.</param>
public sealed record DeleteStep(
    string Path, Side On, bool IsDirectory, bool Recursive, int Files, int Directories, long Bytes) : SyncStep(Path);

/// <param name="Path">Where the file goes, on the side opposite to <paramref name="From"/>.</param>
/// <param name="ReplacedSize">Size of the file being replaced, or -1 when the target does not exist.</param>
public sealed record CopyStep(string Path, string SourcePath, Side From, long Size, long ReplacedSize = -1) : SyncStep(Path);

/// <param name="Direction">The only allowed direction, or null (Union) when the user picks the winner.</param>
public sealed record ConflictStep(
    string Path, string PcPath, string SmcPath, long PcSize, long SmcSize, DateTime? PcModified, SyncDirection? Direction)
    : SyncStep(Path);

public sealed record SkipStep(string Path, SkipReason Reason) : SyncStep(Path);

public sealed record IgnoreStep(string Path, IgnoreReason Reason) : SyncStep(Path);

public sealed class SyncPlan(IReadOnlyList<SyncStep> steps)
{
    public IReadOnlyList<SyncStep> Steps { get; } = new ReadOnlyCollection<SyncStep>([.. steps]);

    public int Copies => Steps.OfType<CopyStep>().Count();
    public int Conflicts => Steps.OfType<ConflictStep>().Count();
    public int Skips => Steps.OfType<SkipStep>().Count();
    public int Ignores => Steps.OfType<IgnoreStep>().Count();
    public int MakeDirectories => Steps.OfType<MakeDirectoryStep>().Count();
    public int FilesToDelete => Steps.OfType<DeleteStep>().Sum(d => d.Files);
    public int DirectoriesToDelete => Steps.OfType<DeleteStep>().Sum(d => d.Directories);
    public bool HasDeletions => Steps.OfType<DeleteStep>().Any();

    /// <summary>Nothing would be copied, made, asked or deleted.</summary>
    public bool IsEmpty => !Steps.Any(s => s is CopyStep or ConflictStep or MakeDirectoryStep or DeleteStep);
}
