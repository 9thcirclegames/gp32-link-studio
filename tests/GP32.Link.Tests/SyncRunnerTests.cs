using GP32.Link.Core.Sync;
using Xunit;

namespace GP32.Link.Tests;

public class SyncRunnerTests
{
    private static Task<SyncReport> Run(
        SyncPlan plan, MemoryStore pc, MemoryStore smc, IConflictResolver? resolver = null,
        List<SyncEvent>? events = null, CancellationToken ct = default, IProgress<SyncProgress>? progress = null) =>
        new SyncRunner(pc, smc).RunAsync(plan, resolver ?? new ScriptedResolver(new ConflictAnswer(ConflictChoice.Skip)), progress,
            e => events?.Add(e), ct);

    private static SyncPlan PlanOf(params SyncStep[] steps) => new(steps);

    [Fact]
    public async Task NewFileToTheSmc_IsReadThenPut_WithoutDelete()
    {
        var pc = new MemoryStore(true).File("A.FXE", 10);
        var smc = new MemoryStore(false);

        var report = await Run(PlanOf(new CopyStep("A.FXE", "A.FXE", Side.Pc, 10)), pc, smc);

        Assert.Equal(["read A.FXE"], pc.Calls);
        Assert.Equal(["write A.FXE"], smc.Calls);
        Assert.Equal((1, 0, 10), (report.Copied, report.Overwritten, report.BytesCopied));
        Assert.True(report.IsClean);
    }

    [Fact]
    public async Task OverwriteOnTheSmc_ReadsFirst_ChecksSpace_Removes_ThenPuts()
    {
        var log = new CallLog();
        var pc = new MemoryStore(true) { Journal = log, Label = "pc" }.File("A.FXE", 10);
        var smc = new MemoryStore(false, free: 5) { Journal = log, Label = "smc" }.File("A.FXE", 8);
        var conflict = new ConflictStep("A.FXE", "A.FXE", "A.FXE", 10, 8, null, SyncDirection.PcToSmc);

        var report = await Run(PlanOf(conflict), pc, smc, new ScriptedResolver(new ConflictAnswer(ConflictChoice.UsePc)));

        Assert.Equal(["pc: read A.FXE", "smc: free", "smc: delete A.FXE", "smc: write A.FXE"], log.Calls);
        Assert.Equal(["free", "delete A.FXE", "write A.FXE"], smc.Calls);
        Assert.Equal(["read A.FXE"], pc.Calls);
        Assert.Equal(10, smc.SizeOf("A.FXE"));
        Assert.Equal(1, report.Overwritten);
    }

    [Fact]
    public async Task OverwriteOnThePc_WritesOverTheFile_WithoutDelete()
    {
        var pc = new MemoryStore(true).File("A.FXE", 4);
        var smc = new MemoryStore(false).File("A.FXE", 9);
        var conflict = new ConflictStep("A.FXE", "A.FXE", "A.FXE", 4, 9, null, SyncDirection.SmcToPc);

        await Run(PlanOf(conflict), pc, smc, new ScriptedResolver(new ConflictAnswer(ConflictChoice.UseSmc)));

        Assert.Equal(["write A.FXE"], pc.Calls);
        Assert.Equal(9, pc.SizeOf("A.FXE"));
    }

    [Fact]
    public async Task NotEnoughSpace_HasATypedReason()
    {
        var pc = new MemoryStore(true).File("A.FXE", 100);
        var smc = new MemoryStore(false, free: 10).File("A.FXE", 20);
        var conflict = new ConflictStep("A.FXE", "A.FXE", "A.FXE", 100, 20, null, SyncDirection.PcToSmc);
        var events = new List<SyncEvent>();

        var report = await Run(PlanOf(conflict), pc, smc, new ScriptedResolver(new ConflictAnswer(ConflictChoice.UsePc)), events);

        Assert.Equal(["free"], smc.Calls);
        Assert.Equal(20, smc.SizeOf("A.FXE"));
        var failure = Assert.Single(report.Failures);
        Assert.Equal(FailureReason.NotEnoughSpace, failure.Failure);
        Assert.Equal("not enough free space; the existing file was kept", failure.Detail);
        Assert.Empty(report.Lost);
    }

    [Fact]
    public async Task ApplyToRest_AsksOnce_AndReportsHowManyConflictsRemain()
    {
        var pc = new MemoryStore(true).File("A", 1).File("B", 1).File("C", 1);
        var smc = new MemoryStore(false).File("A", 2).File("B", 2).File("C", 2);
        var steps = new[] { "A", "B", "C" }
            .Select(n => new ConflictStep(n, n, n, 1, 2, null, SyncDirection.PcToSmc)).ToArray();
        var resolver = new ScriptedResolver(new ConflictAnswer(ConflictChoice.UsePc, ApplyToRest: true));

        var report = await Run(PlanOf(steps), pc, smc, resolver);

        var asked = Assert.Single(resolver.Asked);
        Assert.Equal(2, asked.Remaining);
        Assert.Equal(3, report.Overwritten);
    }

    [Fact]
    public async Task ApplyToRest_WithSkip_SkipsTheRest()
    {
        var pc = new MemoryStore(true).File("A", 1).File("B", 1);
        var smc = new MemoryStore(false).File("A", 2).File("B", 2);
        var steps = new[] { "A", "B" }.Select(n => new ConflictStep(n, n, n, 1, 2, null, SyncDirection.PcToSmc)).ToArray();
        var resolver = new ScriptedResolver(new ConflictAnswer(ConflictChoice.Skip, ApplyToRest: true));

        var report = await Run(PlanOf(steps), pc, smc, resolver);

        Assert.Single(resolver.Asked);
        Assert.Equal((0, 2), (report.Overwritten, report.Skipped));
        Assert.Empty(smc.Calls);
    }

    [Fact]
    public async Task WithoutApplyToRest_EveryConflictIsAsked()
    {
        var pc = new MemoryStore(true).File("A", 1).File("B", 1);
        var smc = new MemoryStore(false).File("A", 2).File("B", 2);
        var steps = new[] { "A", "B" }.Select(n => new ConflictStep(n, n, n, 1, 2, null, SyncDirection.PcToSmc)).ToArray();
        var resolver = new ScriptedResolver(new ConflictAnswer(ConflictChoice.UsePc), new ConflictAnswer(ConflictChoice.Skip));

        var report = await Run(PlanOf(steps), pc, smc, resolver);

        Assert.Equal(2, resolver.Asked.Count);
        Assert.Equal((1, 1), (report.Overwritten, report.Skipped));
    }

    [Fact]
    public async Task UnionConflict_TheChosenSideWins()
    {
        var pc = new MemoryStore(true).File("A", 1);
        var smc = new MemoryStore(false).File("A", 7);
        var conflict = new ConflictStep("A", "A", "A", 1, 7, null, Direction: null);

        await Run(PlanOf(conflict), pc, smc, new ScriptedResolver(new ConflictAnswer(ConflictChoice.UseSmc)));

        Assert.Equal(7, pc.SizeOf("A"));
        Assert.Equal(7, smc.SizeOf("A"));
    }

    [Fact]
    public async Task ACancelAnswer_StopsTheJob()
    {
        var pc = new MemoryStore(true).File("A", 1).File("B", 1);
        var smc = new MemoryStore(false).File("A", 2);
        var plan = PlanOf(
            new ConflictStep("A", "A", "A", 1, 2, null, SyncDirection.PcToSmc),
            new CopyStep("B", "B", Side.Pc, 1));

        var report = await Run(plan, pc, smc, new ScriptedResolver(new ConflictAnswer(ConflictChoice.Cancel)));

        Assert.True(report.Cancelled);
        Assert.False(report.Completed);
        Assert.False(smc.Has("B"));
    }

    [Fact]
    public async Task ACancelledToken_StopsBetweenSteps()
    {
        var pc = new MemoryStore(true).File("A", 1).File("B", 1);
        var smc = new MemoryStore(false);
        using var cts = new CancellationTokenSource();
        smc.Fault = (op, path) =>
        {
            if (op == "write" && path == "A")
                cts.Cancel();
            return null;
        };
        var plan = PlanOf(new CopyStep("A", "A", Side.Pc, 1), new CopyStep("B", "B", Side.Pc, 1));

        var report = await Run(plan, pc, smc, ct: cts.Token);

        Assert.True(report.Cancelled);
        Assert.Equal(1, report.Copied);
        Assert.False(smc.Has("B"));
    }

    [Fact]
    public async Task AFailureOnOneFile_IsRecorded_AndTheJobContinues()
    {
        var pc = new MemoryStore(true).File("A", 1).File("B", 1);
        var smc = new MemoryStore(false)
        {
            Fault = (op, path) => op == "write" && path == "A" ? new IOException("refused") : null,
        };
        var plan = PlanOf(new CopyStep("A", "A", Side.Pc, 1), new CopyStep("B", "B", Side.Pc, 1));

        var report = await Run(plan, pc, smc);

        Assert.Equal(1, report.Copied);
        var failure = Assert.Single(report.Failures);
        Assert.Equal(("A", "refused"), (failure.Path, failure.Detail));
        Assert.False(report.IsClean);
        Assert.True(report.Completed);
    }

    [Fact]
    public async Task AFatalLinkError_StopsTheJobWithAPartialReport()
    {
        var pc = new MemoryStore(true).File("A", 1).File("B", 1);
        var smc = new MemoryStore(false)
        {
            Fault = (op, path) => op == "write" && path == "A" ? new SyncAbortException("link lost") : null,
        };
        var plan = PlanOf(new CopyStep("A", "A", Side.Pc, 1), new CopyStep("B", "B", Side.Pc, 1));

        var report = await Run(plan, pc, smc);

        Assert.Equal("link lost", report.Aborted);
        Assert.Equal(0, report.Copied);
        Assert.False(smc.Has("B"));
    }

    [Fact]
    public async Task APutThatFailsAfterTheRemove_IsReportedAsLost()
    {
        var pc = new MemoryStore(true).File("A", 5);
        var smc = new MemoryStore(false, free: 100)
        {
            Fault = (op, _) => op == "write" ? new IOException("put failed") : null,
        };
        smc.File("A", 3);
        var conflict = new ConflictStep("A", "A", "A", 5, 3, null, SyncDirection.PcToSmc);

        var report = await Run(PlanOf(conflict), pc, smc, new ScriptedResolver(new ConflictAnswer(ConflictChoice.UsePc)));

        Assert.False(smc.Has("A"));
        Assert.Equal("A", Assert.Single(report.Lost).Path);
        Assert.Equal(0, report.Overwritten);
        Assert.False(report.IsClean);
    }

    [Fact]
    public async Task ALinkErrorAfterTheRemove_IsLostAndAborts()
    {
        var pc = new MemoryStore(true).File("A", 5);
        var smc = new MemoryStore(false, free: 100)
        {
            Fault = (op, _) => op == "write" ? new SyncAbortException("gone") : null,
        };
        smc.File("A", 3);
        var conflict = new ConflictStep("A", "A", "A", 5, 3, null, SyncDirection.PcToSmc);

        var report = await Run(PlanOf(conflict), pc, smc, new ScriptedResolver(new ConflictAnswer(ConflictChoice.UsePc)));

        Assert.Single(report.Lost);
        Assert.Equal("gone", report.Aborted);
    }

    [Fact]
    public async Task ALinkErrorDuringTheRemove_IsReportedAsLostBecauseTheFileMayBeGone()
    {
        var pc = new MemoryStore(true).File("A", 5);
        var smc = new MemoryStore(false, free: 100)
        {
            Fault = (op, _) => op == "delete" ? new SyncAbortException("gone") : null,
        };
        smc.File("A", 3);
        var conflict = new ConflictStep("A", "A", "A", 5, 3, null, SyncDirection.PcToSmc);

        var report = await Run(PlanOf(conflict), pc, smc, new ScriptedResolver(new ConflictAnswer(ConflictChoice.UsePc)));

        Assert.Equal("A", Assert.Single(report.Lost).Path);
        Assert.Equal("gone", report.Aborted);
        Assert.DoesNotContain("write A", smc.Calls);
    }

    [Fact]
    public async Task AResolverThatCancels_StillCancels()
    {
        var pc = new MemoryStore(true).File("A", 5);
        var smc = new MemoryStore(false, free: 100).File("A", 3);
        var conflict = new ConflictStep("A", "A", "A", 5, 3, null, SyncDirection.PcToSmc);
        using var cts = new CancellationTokenSource();
        var resolver = new CancellingResolver(cts, new ConflictAnswer(ConflictChoice.UsePc));

        var report = await Run(PlanOf(conflict), pc, smc, resolver, ct: cts.Token);

        Assert.True(report.Cancelled);
        Assert.DoesNotContain("delete A", smc.Calls);
        Assert.Equal(3, smc.SizeOf("A"));
    }

    [Fact]
    public async Task AResolverThatThrows_AbortsTheJob_WithItsMessage()
    {
        var pc = new MemoryStore(true).File("B", 1).File("A", 1);
        var smc = new MemoryStore(false).File("A", 2);
        var plan = PlanOf(
            new ConflictStep("A", "A", "A", 1, 2, null, Direction: null),
            new CopyStep("B", "B", Side.Pc, 1));
        var events = new List<SyncEvent>();

        var report = await Run(plan, pc, smc, new ThrowingResolver(new IOException("prompt failed")), events);

        Assert.Equal("prompt failed", report.Aborted);
        Assert.Empty(report.Failures);
        Assert.DoesNotContain(events, e => e.Path == "A");
        Assert.False(smc.Has("B"));
    }

    [Fact]
    public async Task ATargetProtectedFailure_IsTyped_Counted_AndTheJobContinues()
    {
        var pc = new MemoryStore(true).File("A", 1).File("B", 1);
        var smc = new MemoryStore(false)
        {
            Fault = (op, path) => op == "write" && path == "A" ? new TargetProtectedException("A") : null,
        };
        var plan = PlanOf(new CopyStep("A", "A", Side.Pc, 1), new CopyStep("B", "B", Side.Pc, 1));

        var report = await Run(plan, pc, smc);

        Assert.Equal(1, report.Copied);
        var failure = Assert.Single(report.Failures);
        Assert.Equal(FailureReason.TargetProtected, failure.Failure);
        Assert.Equal(new TargetProtectedException("A").Message, failure.Detail);
        Assert.True(smc.Has("B"));
    }

    [Fact]
    public async Task ParentFolderFailure_HasATypedReason()
    {
        var pc = new MemoryStore(true).File("D\\A", 1);
        var smc = new MemoryStore(false)
        {
            Fault = (op, path) => op == "mkdir" && path == "D" ? new IOException("no") : null,
        };
        var plan = PlanOf(new MakeDirectoryStep("D", Side.Smc), new CopyStep("D\\A", "D\\A", Side.Pc, 1));

        var report = await Run(plan, pc, smc);

        var parentFailure = Assert.Single(report.Failures, e => e.Path == "D\\A");
        Assert.Equal(FailureReason.ParentFolderFailed, parentFailure.Failure);
        Assert.Equal("parent folder could not be created", parentFailure.Detail);
    }

    [Fact]
    public async Task AFolderThatCannotBeMade_FailsItsContentWithoutTouchingTheStore()
    {
        var pc = new MemoryStore(true).File("D\\A", 1).File("OK", 1);
        var smc = new MemoryStore(false)
        {
            Fault = (op, path) => op == "mkdir" && path == "D" ? new IOException("no") : null,
        };
        var plan = PlanOf(
            new MakeDirectoryStep("D", Side.Smc), new CopyStep("D\\A", "D\\A", Side.Pc, 1), new CopyStep("OK", "OK", Side.Pc, 1));

        var report = await Run(plan, pc, smc);

        Assert.Equal(2, report.Failures.Count);
        Assert.Equal(1, report.Copied);
        Assert.Equal(["write OK"], smc.Calls);
    }

    [Fact]
    public async Task AMirrorNeverOverwritesAgainstItsDirection()
    {
        var pc = new MemoryStore(true).File("A", 1);
        var smc = new MemoryStore(false).File("A", 2);
        var conflict = new ConflictStep("A", "A", "A", 1, 2, null, SyncDirection.PcToSmc);

        var report = await Run(PlanOf(conflict), pc, smc, new ScriptedResolver(new ConflictAnswer(ConflictChoice.UseSmc)));

        Assert.Equal(1, report.Skipped);
        Assert.Empty(pc.Calls);
        Assert.Empty(smc.Calls);
    }

    [Fact]
    public async Task AKeptChoice_IsASkipWithKeptReason()
    {
        var pc = new MemoryStore(true).File("A", 1).File("B", 1);
        var smc = new MemoryStore(false).File("A", 2).File("B", 2);
        var plan = PlanOf(
            new ConflictStep("A", "A", "A", 1, 2, null, Direction: null),
            new ConflictStep("B", "B", "B", 1, 2, null, Direction: SyncDirection.PcToSmc));
        var events = new List<SyncEvent>();
        var resolver = new ScriptedResolver(
            new ConflictAnswer(ConflictChoice.Skip),
            new ConflictAnswer(ConflictChoice.UseSmc));

        var report = await Run(plan, pc, smc, resolver, events);

        Assert.Equal(2, report.Skipped);
        Assert.Equal(2, events.Count);
        Assert.All(events, e =>
        {
            Assert.Equal(SyncEventKind.Skipped, e.Kind);
            Assert.Equal(SkipReason.Kept, e.Skip);
            Assert.Null(e.Detail);
        });
    }

    [Fact]
    public async Task Deletions_UseTheRightOperationForEachSide()
    {
        var pc = new MemoryStore(true).File("OLD\\X", 1).File("Z", 1);
        var smc = new MemoryStore(false).File("D\\F", 1);
        var plan = PlanOf(
            new DeleteStep("OLD", Side.Pc, true, true, 1, 2, 1),
            new DeleteStep("Z", Side.Pc, false, false, 1, 0, 1),
            new DeleteStep("D\\F", Side.Smc, false, false, 1, 0, 1),
            new DeleteStep("D", Side.Smc, true, false, 0, 1, 0));

        var report = await Run(plan, pc, smc);

        Assert.Equal(["rmdir* OLD", "delete Z"], pc.Calls);
        Assert.Equal(["delete D\\F", "rmdir D"], smc.Calls);
        Assert.Equal((3, 3), (report.DeletedFiles, report.DeletedDirectories));
    }

    [Fact]
    public async Task SkippedAndIgnoredSteps_CarryTypedReasons()
    {
        var events = new List<SyncEvent>();
        var plan = PlanOf(new SkipStep("A", SkipReason.SameSize), new IgnoreStep("B", IgnoreReason.NotDos83));

        var report = await Run(plan, new MemoryStore(true), new MemoryStore(false), events: events);

        Assert.Equal((1, 1), (report.Skipped, report.Ignored));
        Assert.Equal(SkipReason.SameSize, Assert.Single(events, e => e.Kind == SyncEventKind.Skipped).Skip);
        Assert.Equal(IgnoreReason.NotDos83, Assert.Single(events, e => e.Kind == SyncEventKind.Ignored).Ignore);
        Assert.All(events, e => Assert.Null(e.Detail));
    }

    [Fact]
    public async Task Events_CarryDetailOnlyOnFailures()
    {
        var pc = new MemoryStore(true).File("GOOD", 1).File("BAD", 1).File("LOST", 3).File("OLD", 1);
        var smc = new MemoryStore(false)
        {
            Fault = (op, path) => op == "write" && path is "BAD" or "LOST" ? new IOException("refused") : null,
        }.File("LOST", 2);
        var plan = PlanOf(
            new MakeDirectoryStep("NEW", Side.Smc),
            new CopyStep("GOOD", "GOOD", Side.Pc, 1),
            new SkipStep("SKIP", SkipReason.SameSize),
            new IgnoreStep("IGNORE", IgnoreReason.NotDos83),
            new DeleteStep("OLD", Side.Pc, false, false, 1, 0, 1),
            new CopyStep("BAD", "BAD", Side.Pc, 1),
            new ConflictStep("LOST", "LOST", "LOST", 3, 2, null, SyncDirection.PcToSmc));
        var events = new List<SyncEvent>();

        await Run(plan, pc, smc, new ScriptedResolver(new ConflictAnswer(ConflictChoice.UsePc)), events);

        Assert.Contains(events, e => e.Kind == SyncEventKind.Failed);
        Assert.Contains(events, e => e.Kind == SyncEventKind.Lost);
        Assert.All(events, e =>
        {
            Assert.Equal(e.Kind == SyncEventKind.Skipped, e.Skip is not null);
            Assert.Equal(e.Kind == SyncEventKind.Ignored, e.Ignore is not null);
            Assert.Equal(e.Kind is SyncEventKind.Failed or SyncEventKind.Lost, e.Detail is not null);
        });
    }

    [Fact]
    public async Task ACancelAnswer_SendsTheTerminalProgressReport()
    {
        var pc = new MemoryStore(true).File("A", 1);
        var smc = new MemoryStore(false).File("A", 2);
        var plan = PlanOf(new ConflictStep("A", "A", "A", 1, 2, null, Direction: null));
        var progress = new ListProgress();

        await Run(plan, pc, smc, new ScriptedResolver(new ConflictAnswer(ConflictChoice.Cancel)), progress: progress);

        Assert.Equal(new SyncProgress(1, 1, "", 0, 0), progress.Reports[^1]);
    }

    [Fact]
    public async Task FileProgressFlood_IsCoalescedMonotonicallyAndKeepsTheFinalReport()
    {
        const int fileSize = 256 * 1024 * 1024;
        var pc = new MemoryStore(true) { ProgressSteps = 1_000_000 }.File("LARGE.BIN", fileSize);
        var smc = new MemoryStore(false) { ProgressSteps = 1_000_000 };
        var progress = new ListProgress();
        var plan = PlanOf(new CopyStep("LARGE.BIN", "LARGE.BIN", Side.Pc, fileSize));

        var report = await Run(plan, pc, smc, progress: progress);

        Assert.True(report.IsClean);
        var fileReports = progress.Reports.Where(p => p.Path == "LARGE.BIN" && p.FileTotal == fileSize).ToArray();
        Assert.True(fileReports.Length < 250, $"Forwarded {fileReports.Length} file progress reports.");
        Assert.Contains(fileReports, p => p.FileBytes == p.FileTotal);
        for (var i = 1; i < fileReports.Length; i++)
            Assert.True(fileReports[i].FileBytes >= fileReports[i - 1].FileBytes, $"Progress regressed from {fileReports[i - 1].FileBytes} to {fileReports[i].FileBytes}.");
    }

    [Theory]
    [InlineData("completed")]
    [InlineData("token cancelled")]
    [InlineData("cancel answer")]
    [InlineData("sync abort")]
    [InlineData("resolver failure")]
    public async Task EveryExit_EndsWithATerminalProgressReport(string exit)
    {
        var pc = new MemoryStore(true).File("A", 1);
        var smc = new MemoryStore(false).File("A", 2);
        var progress = new ListProgress();
        var plan = PlanOf();
        IConflictResolver? resolver = null;
        using var cts = new CancellationTokenSource();

        switch (exit)
        {
            case "token cancelled":
                plan = PlanOf(new CopyStep("A", "A", Side.Pc, 1));
                cts.Cancel();
                break;
            case "cancel answer":
                plan = PlanOf(new ConflictStep("A", "A", "A", 1, 2, null, Direction: null));
                resolver = new ScriptedResolver(new ConflictAnswer(ConflictChoice.Cancel));
                break;
            case "sync abort":
                smc.Fault = (op, path) => op == "delete" && path == "A" ? new SyncAbortException("link lost") : null;
                plan = PlanOf(new DeleteStep("A", Side.Smc, false, false, 1, 0, 1));
                break;
            case "resolver failure":
                plan = PlanOf(new ConflictStep("A", "A", "A", 1, 2, null, Direction: null));
                resolver = new ThrowingResolver(new IOException("prompt failed"));
                break;
        }

        await Run(plan, pc, smc, resolver, ct: cts.Token, progress: progress);

        Assert.Equal(new SyncProgress(plan.Steps.Count, plan.Steps.Count, "", 0, 0), progress.Reports[^1]);
    }

    [Fact]
    public async Task TheSummaryAddsUp()
    {
        var pc = new MemoryStore(true)
            .File("NEW", 1).File("OVERWRITE", 4).File("KEPT", 2).File("DELETE", 1).File("BAD", 1).File("LOST", 5);
        var smc = new MemoryStore(false)
        {
            Fault = (op, path) => op == "write" && path is "BAD" or "LOST" ? new IOException("refused") : null,
        }.File("OVERWRITE", 2).File("KEPT", 3).File("LOST", 2);
        var plan = PlanOf(
            new MakeDirectoryStep("DIR", Side.Pc),
            new CopyStep("NEW", "NEW", Side.Pc, 1),
            new ConflictStep("OVERWRITE", "OVERWRITE", "OVERWRITE", 4, 2, null, SyncDirection.PcToSmc),
            new ConflictStep("KEPT", "KEPT", "KEPT", 2, 3, null, SyncDirection.PcToSmc),
            new SkipStep("SAME", SkipReason.SameSize),
            new IgnoreStep("IGNORE", IgnoreReason.NotDos83),
            new DeleteStep("DELETE", Side.Pc, false, false, 1, 0, 1),
            new CopyStep("BAD", "BAD", Side.Pc, 1),
            new ConflictStep("LOST", "LOST", "LOST", 5, 2, null, SyncDirection.PcToSmc));
        var resolver = new ScriptedResolver(
            new ConflictAnswer(ConflictChoice.UsePc),
            new ConflictAnswer(ConflictChoice.Skip),
            new ConflictAnswer(ConflictChoice.UsePc));

        var report = await Run(plan, pc, smc, resolver);

        var summarySteps = report.MadeDirectories + report.Copied + report.Overwritten + report.Skipped + report.Ignored +
            report.DeletedFiles + report.DeletedDirectories + report.Failures.Count + report.Lost.Count;
        Assert.Equal(plan.Steps.Count, summarySteps);
    }

    [Trait("Category", "Timing")]
    [Fact]
    public async Task FailedFolders_Scale()
    {
        const int folderCount = 20_000;
        var pc = new MemoryStore(true);
        var smc = new MemoryStore(false)
        {
            Fault = (op, _) => op == "mkdir" ? new IOException("no") : null,
        };
        var steps = new List<SyncStep>(folderCount * 2);
        for (var i = 0; i < folderCount; i++)
        {
            var directory = $"D{i:00000}";
            pc.File($"{directory}\\A", 1);
            steps.Add(new MakeDirectoryStep(directory, Side.Smc));
            steps.Add(new CopyStep($"{directory}\\A", $"{directory}\\A", Side.Pc, 1));
        }

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var report = await Run(new SyncPlan(steps), pc, smc);
        stopwatch.Stop();

        Assert.Equal(folderCount * 2, report.Failures.Count);
        // The indexed lookup takes about 850 ms here; a quadratic scan took about 5.9 s.
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(3), $"Failed-folder check took {stopwatch.Elapsed.TotalMilliseconds:F0} ms.");
    }

    [Fact]
    public async Task EndToEnd_UnionOfTwoTreesLeavesBothWithEverything()
    {
        var pc = new MemoryStore(true).File("GAME\\P.FXE", 3).Dir("EMPTYPC");
        var smc = new MemoryStore(false).File("GAME\\S.FXE", 4).File("GPSYS\\C.CFG", 1);
        var plan = SyncPlanner.PlanSync(SyncMode.Union, await TreeWalker.ScanAsync(pc), await TreeWalker.ScanAsync(smc), new SyncOptions());

        var report = await Run(plan, pc, smc);

        Assert.True(report.IsClean);
        foreach (var path in new[] { "GAME\\P.FXE", "GAME\\S.FXE", "GPSYS\\C.CFG", "EMPTYPC" })
        {
            Assert.True(pc.Has(path), $"PC lacks {path}");
            Assert.True(smc.Has(path), $"SMC lacks {path}");
        }
    }

    [Fact]
    public void Progress_FractionNeverExceedsOne()
    {
        Assert.Equal(1, new SyncProgress(0, 0, "", 0, 0).Fraction);
        Assert.Equal(0.25, new SyncProgress(1, 4, "A", 0, 0).Fraction);
        Assert.Equal(0.375, new SyncProgress(1, 4, "A", 50, 100).Fraction);
        Assert.Equal(1, new SyncProgress(3, 4, "A", 500, 100).Fraction);
    }
}
