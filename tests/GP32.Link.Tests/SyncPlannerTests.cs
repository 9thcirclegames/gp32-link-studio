using GP32.Link.Core.Sync;
using Xunit;
using Xunit.Abstractions;

namespace GP32.Link.Tests;

public class SyncPlannerTests
{
    private readonly ITestOutputHelper _output;

    public SyncPlannerTests(ITestOutputHelper output) => _output = output;

    private static Task<SyncTree> Tree(MemoryStore store) => TreeWalker.ScanAsync(store);

    private static async Task<SyncPlan> Plan(SyncMode mode, MemoryStore pc, MemoryStore smc, bool skipSame = false) =>
        SyncPlanner.PlanSync(mode, await Tree(pc), await Tree(smc), new SyncOptions(skipSame));

    [Fact]
    public async Task Union_CopiesWhatIsMissingToBothSides()
    {
        var pc = new MemoryStore(true).File("GAME\\PCONLY.FXE", 10).Dir("NEWPC");
        var smc = new MemoryStore(false).Dir("GAME").File("GAME\\SMCONLY.FXE", 20);

        var plan = await Plan(SyncMode.Union, pc, smc);

        Assert.Contains(new CopyStep("GAME\\PCONLY.FXE", "GAME\\PCONLY.FXE", Side.Pc, 10), plan.Steps);
        Assert.Contains(new CopyStep("GAME\\SMCONLY.FXE", "GAME\\SMCONLY.FXE", Side.Smc, 20), plan.Steps);
        Assert.Contains(new MakeDirectoryStep("NEWPC", Side.Smc), plan.Steps);
        Assert.False(plan.HasDeletions);
    }

    [Fact]
    public async Task Union_FileOnBothSides_IsAConflictWithoutDirection()
    {
        var pc = new MemoryStore(true).File("GAME\\A.FXE", 10);
        var smc = new MemoryStore(false).File("GAME\\A.FXE", 11);

        var plan = await Plan(SyncMode.Union, pc, smc);

        var conflict = Assert.Single(plan.Steps.OfType<ConflictStep>());
        Assert.Null(conflict.Direction);
        Assert.Equal((10, 11), (conflict.PcSize, conflict.SmcSize));
        Assert.Equal(new DateTime(2026, 12, 8), conflict.PcModified);
    }

    [Fact]
    public async Task Union_SameSize_IsSkippedOnlyWhenAsked()
    {
        var pc = new MemoryStore(true).File("A.FXE", 10);
        var smc = new MemoryStore(false).File("A.FXE", 10);

        Assert.Single((await Plan(SyncMode.Union, pc, smc, skipSame: true)).Steps.OfType<SkipStep>());
        Assert.Single((await Plan(SyncMode.Union, pc, smc, skipSame: false)).Steps.OfType<ConflictStep>());
    }

    [Fact]
    public async Task Union_PcNamesTheSmcCannotHold_AreIgnoredWithTheirContent()
    {
        var pc = new MemoryStore(true).File("My Game.fxe", 1).File("LONGFOLDERNAME\\OK.FXE", 1).File("GOOD.FXE", 1);
        var smc = new MemoryStore(false);

        var plan = await Plan(SyncMode.Union, pc, smc);

        Assert.Contains(new IgnoreStep("My Game.fxe", IgnoreReason.NotDos83), plan.Steps);
        Assert.Contains(new IgnoreStep("LONGFOLDERNAME", IgnoreReason.NotDos83), plan.Steps);
        Assert.DoesNotContain(plan.Steps, s => s.Path == "LONGFOLDERNAME\\OK.FXE");
        Assert.Single(plan.Steps.OfType<CopyStep>());
    }

    [Fact]
    public async Task Union_SmcNamesAreOnlyCheckedAgainstThePcRules()
    {
        var smc = new MemoryStore(false).File("A B.FXE", 1);
        var plan = await Plan(SyncMode.Union, new MemoryStore(true), smc);
        Assert.Single(plan.Steps.OfType<CopyStep>());
    }

    [Fact]
    public async Task Union_SmcNamesThePcCannotHold_AreIgnoredWithTheirContent()
    {
        var smc = new MemoryStore(false)
            .File("CON.TXT", 1)
            .File("A.", 2)
            .File("A?B\\CHILD.TXT", 3);

        var plan = await Plan(SyncMode.Union, new MemoryStore(true), smc);

        Assert.Contains(new IgnoreStep("CON.TXT", IgnoreReason.NotValidOnPc), plan.Steps);
        Assert.Contains(new IgnoreStep("A.", IgnoreReason.NotValidOnPc), plan.Steps);
        Assert.Contains(new IgnoreStep("A?B", IgnoreReason.NotValidOnPc), plan.Steps);
        Assert.DoesNotContain(plan.Steps, step => step.Path == "A?B\\CHILD.TXT");
        Assert.DoesNotContain(plan.Steps, step => step is CopyStep or MakeDirectoryStep);
    }

    [Fact]
    public async Task Union_FileAgainstFolder_IsIgnoredAndItsContentLeftAlone()
    {
        var pc = new MemoryStore(true).File("X", 1);
        var smc = new MemoryStore(false).File("X\\INSIDE.TXT", 1);

        var plan = await Plan(SyncMode.Union, pc, smc);

        Assert.Equal([new IgnoreStep("X", IgnoreReason.TypeMismatch)], plan.Steps);
    }

    [Fact]
    public async Task Union_PcCaseCollision_IsIgnoredWholeAndNothingIsCopied()
    {
        var pc = new MemoryStore(true, caseSensitive: true).File("GAME\\A.TXT", 1).File("GAME\\a.txt", 2);

        var plan = await Plan(SyncMode.Union, pc, new MemoryStore(false));

        var collision = Assert.Single(plan.Steps.OfType<IgnoreStep>());
        Assert.Equal(new IgnoreStep("GAME\\A.TXT", IgnoreReason.CaseCollision), collision);
        Assert.DoesNotContain(plan.Steps, step => step is CopyStep);
    }

    [Fact]
    public async Task Union_FolderCaseCollision_BlocksTheChildren()
    {
        var pc = new MemoryStore(true, caseSensitive: true).File("D\\X.TXT", 1).File("d\\Y.TXT", 2);

        var plan = await Plan(SyncMode.Union, pc, new MemoryStore(false));

        Assert.Equal([new IgnoreStep("D", IgnoreReason.CaseCollision)], plan.Steps);
        Assert.DoesNotContain(plan.Steps, step => step.Path.Contains('\\'));
    }

    [Fact]
    public async Task MirrorToPc_TargetCollision_IsNeverOverwrittenOrDeleted()
    {
        var smc = new MemoryStore(false).File("A.TXT", 1);
        var pc = new MemoryStore(true, caseSensitive: true).File("A.TXT", 1).File("a.TXT", 2);

        var plan = await Plan(SyncMode.MirrorToPc, pc, smc);

        Assert.Equal([new IgnoreStep("A.TXT", IgnoreReason.CaseCollision)], plan.Steps);
        Assert.DoesNotContain(plan.Steps, step => step is CopyStep or DeleteStep or ConflictStep);
    }

    [Fact]
    public void Plan_NodeUnderACollisionNode_GetsNoStep()
    {
        var pc = new SyncTree();
        pc.Add(new SyncNode("D", true, 0, null));
        pc.Add(new SyncNode("d", true, 0, null));
        pc.Add(new SyncNode("D\\X.TXT", false, 1, null));

        var plan = SyncPlanner.PlanSync(SyncMode.Union, pc, new SyncTree(), new SyncOptions());

        Assert.Equal([new IgnoreStep("D", IgnoreReason.CaseCollision)], plan.Steps);
    }

    [Fact]
    public async Task Union_ComparesWithoutRegardToCase_AndKeepsTheSmcSpellingOfFolders()
    {
        var pc = new MemoryStore(true).File("Game\\a.fxe", 10).File("Game\\NEW.FXE", 5);
        var smc = new MemoryStore(false).File("GAME\\A.FXE", 10);

        var plan = await Plan(SyncMode.Union, pc, smc);

        Assert.Single(plan.Steps.OfType<ConflictStep>());
        Assert.Contains(plan.Steps, s => s is CopyStep { Path: "GAME\\NEW.FXE", SourcePath: "Game\\NEW.FXE" });
    }

    [Fact]
    public async Task Union_PathTooLongForTheSmc_IsIgnored()
    {
        var pc = new MemoryStore(true).File(new string('A', 250) + ".TXT", 1);

        var plan = await Plan(SyncMode.Union, pc, new MemoryStore(false));

        Assert.Contains(plan.Steps, s => s is IgnoreStep { Reason: IgnoreReason.PathTooLong });
    }

    [Fact]
    public async Task MirrorToSmc_DeletesExtras_FilesFirstThenDeepestFolders_AndNeverUsesRecursiveDelete()
    {
        var pc = new MemoryStore(true).File("GAME\\KEEP.FXE", 5);
        var smc = new MemoryStore(false).File("GAME\\KEEP.FXE", 5).File("OLD\\SUB\\X.TXT", 1).File("OLD\\Y.TXT", 2).File("Z.TXT", 3);

        var plan = await Plan(SyncMode.MirrorToSmc, pc, smc, skipSame: true);

        var deletes = plan.Steps.OfType<DeleteStep>().ToList();
        Assert.All(deletes, d => Assert.False(d.Recursive));
        Assert.Equal(["OLD\\SUB\\X.TXT", "OLD\\Y.TXT", "Z.TXT", "OLD\\SUB", "OLD"], deletes.Select(d => d.Path));
        Assert.Equal((3, 2), (plan.FilesToDelete, plan.DirectoriesToDelete));
        Assert.Equal(deletes.Count, plan.Steps.TakeWhile(s => s is DeleteStep).Count());
    }

    [Fact]
    public async Task MirrorToPc_RemovesAnExtraFolderInOnePiece_WithItsCounts()
    {
        var pc = new MemoryStore(true).File("GAME\\KEEP.FXE", 5).File("OLD\\SUB\\X.TXT", 10).File("OLD\\Y.TXT", 20).File("Z.TXT", 3);
        var smc = new MemoryStore(false).File("GAME\\KEEP.FXE", 5);

        var plan = await Plan(SyncMode.MirrorToPc, pc, smc, skipSame: true);

        var deletes = plan.Steps.OfType<DeleteStep>().ToList();
        Assert.Equal(2, deletes.Count);
        var folder = deletes.Single(d => d.IsDirectory);
        Assert.Equal(("OLD", true, 2, 2, 30), (folder.Path, folder.Recursive, folder.Files, folder.Directories, folder.Bytes));
        Assert.Contains(deletes, d => d is { Path: "Z.TXT", IsDirectory: false });
        Assert.All(deletes, d => Assert.Equal(Side.Pc, d.On));
    }

    [Fact]
    public async Task Mirror_ConflictsHaveAFixedDirection()
    {
        var pc = new MemoryStore(true).File("A.FXE", 1);
        var smc = new MemoryStore(false).File("A.FXE", 2);

        Assert.Equal(SyncDirection.PcToSmc, Assert.Single((await Plan(SyncMode.MirrorToSmc, pc, smc)).Steps.OfType<ConflictStep>()).Direction);
        Assert.Equal(SyncDirection.SmcToPc, Assert.Single((await Plan(SyncMode.MirrorToPc, pc, smc)).Steps.OfType<ConflictStep>()).Direction);
    }

    [Fact]
    public async Task Mirror_FromAnEmptySourceIntoAFullTarget_IsRefused()
    {
        var full = new MemoryStore(false).File("GAME\\A.FXE", 1);

        var toSmc = await Assert.ThrowsAsync<SyncPlanException>(() => Plan(SyncMode.MirrorToSmc, new MemoryStore(true), full));
        Assert.Equal(SyncPlanProblem.SourceEmpty, toSmc.Problem);
        await Assert.ThrowsAsync<SyncPlanException>(() => Plan(SyncMode.MirrorToPc, new MemoryStore(true).File("A", 1), new MemoryStore(false)));
        Assert.True((await Plan(SyncMode.MirrorToSmc, new MemoryStore(true), new MemoryStore(false))).IsEmpty);
    }

    [Fact]
    public async Task Mirror_SourceWithOnlyTheFourEmptyFolders_IntoAFullTarget_IsRefused()
    {
        var pcSource = new MemoryStore(true).Dir("GAME").Dir("GPETC").Dir("GPMM").Dir("GPSYS");
        var smcFull = new MemoryStore(false).File("GAME\\A.FXE", 1);
        var smcSource = new MemoryStore(false).Dir("GAME").Dir("GPETC").Dir("GPMM").Dir("GPSYS");
        var pcFull = new MemoryStore(true).File("GAME\\A.FXE", 1);

        var toSmc = await Assert.ThrowsAsync<SyncPlanException>(() => Plan(SyncMode.MirrorToSmc, pcSource, smcFull));
        var toPc = await Assert.ThrowsAsync<SyncPlanException>(() => Plan(SyncMode.MirrorToPc, pcFull, smcSource));

        Assert.Equal(SyncPlanProblem.SourceEmpty, toSmc.Problem);
        Assert.Equal(SyncPlanProblem.SourceEmpty, toPc.Problem);
    }

    [Fact]
    public async Task Mirror_SourceWithOnlyFoldersIntoFolderOnlyTarget_IsRefusedInBothDirections()
    {
        var pcSource = new MemoryStore(true).Dir("GAME").Dir("GPETC").Dir("GPMM").Dir("GPSYS");
        var smcSource = new MemoryStore(false).Dir("GAME").Dir("GPETC").Dir("GPMM").Dir("GPSYS");
        var folderOnlyPcTarget = new MemoryStore(true).Dir("GAME").Dir("OLD");
        var folderOnlySmcTarget = new MemoryStore(false).Dir("GAME").Dir("OLD");

        var toSmc = await Assert.ThrowsAsync<SyncPlanException>(() => Plan(SyncMode.MirrorToSmc, pcSource, folderOnlySmcTarget));
        var toPc = await Assert.ThrowsAsync<SyncPlanException>(() => Plan(SyncMode.MirrorToPc, folderOnlyPcTarget, smcSource));

        Assert.Equal(SyncPlanProblem.SourceEmpty, toSmc.Problem);
        Assert.Equal(SyncPlanProblem.SourceEmpty, toPc.Problem);
    }

    [Fact]
    public async Task Mirror_SourceWithOnlyNamesTheTargetCannotHold_IsRefused()
    {
        var pcSource = new MemoryStore(true).File("My Game.fxe", 1);
        var smcFull = new MemoryStore(false).File("OLD.FXE", 1);

        var ex = await Assert.ThrowsAsync<SyncPlanException>(() => Plan(SyncMode.MirrorToSmc, pcSource, smcFull));

        Assert.Equal(SyncPlanProblem.SourceEmpty, ex.Problem);
    }

    [Fact]
    public async Task MirrorToPc_SmcWithOnlyNamesThePcCannotHold_IsRefused()
    {
        var smcSource = new MemoryStore(false).File("CON.TXT", 1).File("A.", 2);
        var pcFull = new MemoryStore(true).File("OLD.TXT", 1);

        var ex = await Assert.ThrowsAsync<SyncPlanException>(() => Plan(SyncMode.MirrorToPc, pcFull, smcSource));

        Assert.Equal(SyncPlanProblem.SourceEmpty, ex.Problem);
    }

    [Fact]
    public async Task Mirror_SourceWithOneCopyableFile_IsAccepted()
    {
        var pcSource = new MemoryStore(true).File("NEW.FXE", 1);
        var smcFull = new MemoryStore(false).File("OLD.FXE", 1);

        var plan = await Plan(SyncMode.MirrorToSmc, pcSource, smcFull);

        Assert.Contains(plan.Steps, step => step is CopyStep { Path: "NEW.FXE" });
        Assert.Contains(plan.Steps, step => step is DeleteStep { Path: "OLD.FXE" });
    }

    [Fact]
    public async Task Mirror_TargetEmpty_SourceOnlyFolders_IsNotRefused()
    {
        var pcSource = new MemoryStore(true).Dir("GAME").Dir("GPETC").Dir("GPMM").Dir("GPSYS");

        var plan = await Plan(SyncMode.MirrorToSmc, pcSource, new MemoryStore(false));

        Assert.Equal(4, plan.Steps.OfType<MakeDirectoryStep>().Count());
    }

    [Fact]
    public async Task Mirror_NeverDeletesInsideATypeMismatch()
    {
        var pc = new MemoryStore(true).File("X", 1).File("KEEP.TXT", 1);
        var smc = new MemoryStore(false).File("X\\KEEP.TXT", 1).File("Y.TXT", 1);

        var plan = await Plan(SyncMode.MirrorToSmc, pc, smc);

        var deletes = plan.Steps.OfType<DeleteStep>().Select(d => d.Path).ToList();
        Assert.Equal(["Y.TXT"], deletes);
    }

    [Fact]
    public void Transfer_MapsRootsAndFolderContent_AndAsksAboutExistingFiles()
    {
        var source = new SyncTree();
        source.Add(new SyncNode("Game.fxe", false, 10, null));
        source.Add(new SyncNode("SAVES", true, 0, null));
        source.Add(new SyncNode("SAVES\\S1.DAT", false, 5, null));
        source.Add(new SyncNode("SAVES\\S2.DAT", false, 6, null));
        var target = new SyncTree();
        target.Add(new SyncNode("GAME", true, 0, null));
        target.Add(new SyncNode("GAME\\SAVES", true, 0, null));
        target.Add(new SyncNode("GAME\\SAVES\\S2.DAT", false, 6, null));
        TransferRoot[] roots =
        [
            new("Game.fxe", "GAME\\GAME_12.FXE", false),
            new("SAVES", "GAME\\SAVES", true),
        ];

        var plan = SyncPlanner.PlanTransfer(Side.Pc, roots, source, target);

        Assert.Contains(new CopyStep("GAME\\GAME_12.FXE", "Game.fxe", Side.Pc, 10), plan.Steps);
        Assert.Contains(new CopyStep("GAME\\SAVES\\S1.DAT", "SAVES\\S1.DAT", Side.Pc, 5), plan.Steps);
        var conflict = Assert.Single(plan.Steps.OfType<ConflictStep>());
        Assert.Equal(("GAME\\SAVES\\S2.DAT", "SAVES\\S2.DAT", SyncDirection.PcToSmc), (conflict.SmcPath, conflict.PcPath, conflict.Direction));
        Assert.DoesNotContain(plan.Steps, s => s is MakeDirectoryStep);
    }

    [Fact]
    public void Transfer_RootFileKeepsItsName_ButFolderContentMustBeValid()
    {
        var source = new SyncTree();
        source.Add(new SyncNode("a b.fxe", false, 1, null));
        source.Add(new SyncNode("DIR", true, 0, null));
        source.Add(new SyncNode("DIR\\bad name.txt", false, 1, null));
        source.Add(new SyncNode("MY GAME", true, 0, null));
        source.Add(new SyncNode("MY GAME\\OK.TXT", false, 1, null));
        TransferRoot[] roots = [new("a b.fxe", "a b.fxe", false), new("DIR", "DIR", true), new("MY GAME", "MY GAME", true)];

        var plan = SyncPlanner.PlanTransfer(Side.Pc, roots, source, new SyncTree());

        Assert.Contains(plan.Steps, s => s is CopyStep { Path: "a b.fxe" });
        Assert.Contains(new MakeDirectoryStep("DIR", Side.Smc), plan.Steps);
        Assert.Contains(plan.Steps, s => s is IgnoreStep { Path: "DIR\\bad name.txt", Reason: IgnoreReason.NotDos83 });
        Assert.Contains(new IgnoreStep("MY GAME", IgnoreReason.NotDos83), plan.Steps);
        Assert.DoesNotContain(plan.Steps, s => s.Path == "MY GAME\\OK.TXT");
    }

    [Fact]
    public void Transfer_FromTheSmc_ChecksPcNamesAndTargetsThePc()
    {
        var source = new SyncTree();
        source.Add(new SyncNode("GAME\\A.FXE", false, 3, null));
        var target = new SyncTree();
        target.Add(new SyncNode("A.FXE", false, 4, new DateTime(2026, 1, 1)));

        var plan = SyncPlanner.PlanTransfer(Side.Smc, [new TransferRoot("GAME\\A.FXE", "A.FXE", false)], source, target);

        var conflict = Assert.Single(plan.Steps.OfType<ConflictStep>());
        Assert.Equal((4, 3, SyncDirection.SmcToPc, new DateTime(2026, 1, 1)), (conflict.PcSize, conflict.SmcSize, conflict.Direction, conflict.PcModified));
    }

    [Fact]
    public void Transfer_FromTheSmc_NameInvalidOnPc_IsIgnoredEvenAtTheRoot()
    {
        var source = new SyncTree();
        source.Add(new SyncNode("CON.TXT", false, 3, null));

        var plan = SyncPlanner.PlanTransfer(
            Side.Smc, [new TransferRoot("CON.TXT", "CON.TXT", false)], source, new SyncTree());

        Assert.Equal([new IgnoreStep("CON.TXT", IgnoreReason.NotValidOnPc)], plan.Steps);
    }

    [Fact]
    public void Transfer_CollidedSelectedRoots_AreIgnoredOncePerRoot()
    {
        var source = new SyncTree();
        source.Add(new SyncNode("A.TXT", false, 1, null));
        source.Add(new SyncNode("a.txt", false, 2, null));
        source.Add(new SyncNode("B.TXT", false, 1, null));
        var target = new SyncTree();
        target.Add(new SyncNode("B.TXT", false, 1, null));
        target.Add(new SyncNode("b.txt", false, 2, null));
        TransferRoot[] roots =
        [
            new("A.TXT", "A.TXT", false),
            new("a.txt", "a.txt", false),
            new("B.TXT", "B.TXT", false),
        ];

        var plan = SyncPlanner.PlanTransfer(Side.Pc, roots, source, target);

        Assert.Equal(
            [
                new IgnoreStep("A.TXT", IgnoreReason.CaseCollision),
                new IgnoreStep("a.txt", IgnoreReason.CaseCollision),
                new IgnoreStep("B.TXT", IgnoreReason.CaseCollision),
            ],
            plan.Steps);
    }

    [Trait("Category", "Timing")]
    [Fact]
    public void Plan_BlockedFolders_Scale()
    {
        const int folderCount = 10_000;
        var unionPc = new SyncTree();
        var mirrorSmc = new SyncTree();
        for (var i = 0; i < folderCount; i++)
        {
            var longName = $"LONGFOLDER{i:D5}";
            unionPc.Add(new SyncNode(longName, true, 0, null));
            unionPc.Add(new SyncNode($"{longName}\\A.TXT", false, 1, null));

            var trailingDot = $"F{i:D5}.";
            mirrorSmc.Add(new SyncNode(trailingDot, true, 0, null));
            mirrorSmc.Add(new SyncNode($"{trailingDot}\\A.TXT", false, 1, null));
        }

        var timer = System.Diagnostics.Stopwatch.StartNew();
        var union = SyncPlanner.PlanSync(SyncMode.Union, unionPc, new SyncTree(), new SyncOptions());
        var mirror = SyncPlanner.PlanSync(SyncMode.MirrorToPc, new SyncTree(), mirrorSmc, new SyncOptions());
        timer.Stop();
        _output.WriteLine($"Planner blocked-folder cases: {timer.Elapsed.TotalMilliseconds:F0} ms for {folderCount * 2:N0} nodes per plan.");

        // The indexed lookup takes about 20 ms here; a quadratic scan took about 1.3 s.
        Assert.True(timer.Elapsed < TimeSpan.FromMilliseconds(600), $"Elapsed: {timer.Elapsed.TotalMilliseconds:F0} ms.");
        Assert.Equal(folderCount, union.Ignores);
        Assert.Equal(folderCount, mirror.Ignores);
        Assert.DoesNotContain(union.Steps, step => step is CopyStep);
        Assert.DoesNotContain(mirror.Steps, step => step is CopyStep or MakeDirectoryStep);
    }
}
