using GP32.Link.Core.Sync;
using Xunit;
using Xunit.Sdk;

namespace GP32.Link.Tests;

public sealed class SyncConvergenceTests
{
    private static readonly string[] Names = ["GAME", "GPETC", "GPMM", "GPSYS", "A", "B1", "X.FXE", "Y.BIN", "Z", "W.TXT"];

    [Fact]
    public async Task RandomTrees_ConvergeWithoutLosingFiles_AndAreIdempotent()
    {
        foreach (var mode in Enum.GetValues<SyncMode>())
        for (var i = 0; i < 200; i++)
        {
            var seed = 20261209 + i;
            await WithSeed(seed, async () =>
            {
                var (pc, smc) = CreateStores(new Random(seed));
                var pcBefore = await TreeWalker.ScanAsync(pc);
                var smcBefore = await TreeWalker.ScanAsync(smc);
                var originalPaths = pcBefore.Nodes.Select(n => n.Path).Concat(smcBefore.Nodes.Select(n => n.Path))
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                SyncPlan plan;
                try
                {
                    plan = SyncPlanner.PlanSync(mode, pcBefore, smcBefore, new SyncOptions());
                }
                catch (SyncPlanException ex)
                {
                    Assert.Equal(SyncPlanProblem.SourceEmpty, ex.Problem);
                    AssertMirrorSourceEmptyGuard(mode, pcBefore, smcBefore, seed);
                    return;
                }

                if (mode == SyncMode.Union)
                    Assert.DoesNotContain(plan.Steps, step => step is DeleteStep);

                var report = await Run(plan, pc, smc);
                Assert.True(report.IsClean, $"seed={seed}; mode={mode}; first run was not clean.");

                var pcAfter = await TreeWalker.ScanAsync(pc);
                var smcAfter = await TreeWalker.ScanAsync(smc);
                if (mode == SyncMode.Union)
                {
                    AssertTreesEqual(pcAfter, smcAfter, seed, mode);
                    Assert.True(originalPaths.IsSubsetOf(pcAfter.Nodes.Select(n => n.Path)),
                        $"seed={seed}; Union removed a path present before the run.");
                }
                else
                    AssertTreesEqual(pcAfter, smcAfter, seed, mode);

                var secondPlan = SyncPlanner.PlanSync(mode, pcAfter, smcAfter, new SyncOptions(SkipSameSize: true));
                Assert.True(secondPlan.IsEmpty, $"seed={seed}; mode={mode}; re-plan was not empty.");
            });
        }
    }

    [Fact]
    public async Task RandomTrees_RerunAfterPartialSmcFailure_ConvergesAndPreservesSources()
    {
        foreach (var mode in Enum.GetValues<SyncMode>())
        for (var i = 0; i < 200; i++)
        {
            var seed = 20261209 + i;
            await WithSeed(seed, async () =>
            {
                var (pc, smc) = CreateStores(new Random(seed));
                var pcBefore = await TreeWalker.ScanAsync(pc);
                var smcBefore = await TreeWalker.ScanAsync(smc);
                SyncPlan plan;
                try
                {
                    plan = SyncPlanner.PlanSync(mode, pcBefore, smcBefore, new SyncOptions());
                }
                catch (SyncPlanException ex)
                {
                    Assert.Equal(SyncPlanProblem.SourceEmpty, ex.Problem);
                    AssertMirrorSourceEmptyGuard(mode, pcBefore, smcBefore, seed);
                    return;
                }

                var sources = SourceFiles(plan);
                var mutations = SmcMutationCount(plan, mode);
                var random = new Random(seed ^ 0x5EED_2026);
                var failAt = mutations == 0 ? 0 : random.Next(1, mutations + 1);
                var mutation = 0;
                var faultTriggered = false;
                smc.Fault = (operation, _) =>
                {
                    if (operation is not ("write" or "delete" or "mkdir" or "rmdir"))
                        return null;
                    mutation++;
                    if (mutation == failAt)
                    {
                        faultTriggered = true;
                        return new IOException("seeded SMC mutation fault");
                    }
                    return null;
                };

                var firstReport = await Run(plan, pc, smc);
                smc.Fault = null;
                if (mutations > 0)
                {
                    Assert.True(faultTriggered, $"seed={seed}; mode={mode}; selected SMC mutation was not reached.");
                    Assert.True(firstReport.Failures.Count + firstReport.Lost.Count > 0,
                        $"seed={seed}; mode={mode}; injected failure was not reported.");
                }

                var retryPlan = SyncPlanner.PlanSync(mode, await TreeWalker.ScanAsync(pc), await TreeWalker.ScanAsync(smc), new SyncOptions());
                var retryReport = await Run(retryPlan, pc, smc);
                Assert.True(retryReport.IsClean, $"seed={seed}; mode={mode}; retry was not clean.");

                var pcAfter = await TreeWalker.ScanAsync(pc);
                var smcAfter = await TreeWalker.ScanAsync(smc);
                var finalPlan = SyncPlanner.PlanSync(mode, pcAfter, smcAfter, new SyncOptions(SkipSameSize: true));
                Assert.True(finalPlan.IsEmpty, $"seed={seed}; mode={mode}; plan after retry was not empty.");
                foreach (var source in sources)
                {
                    var store = source.Side == Side.Pc ? pc : smc;
                    Assert.True(store.Has(source.Path), $"seed={seed}; mode={mode}; source {source.Path} was removed.");
                    Assert.Equal(source.Size, store.SizeOf(source.Path));
                }
            });
        }
    }

    [Fact]
    public async Task Rerun_AfterFailure_OnlyRetriesWhatFailed()
    {
        var pc = new MemoryStore(replaces: true).File("A", 3).File("B", 5);
        var smc = new MemoryStore(replaces: false);
        var failed = false;
        smc.Fault = (operation, path) =>
        {
            if (!failed && operation == "write" && path == "B")
            {
                failed = true;
                return new IOException("write failed");
            }
            return null;
        };

        var firstPlan = SyncPlanner.PlanSync(SyncMode.Union, await TreeWalker.ScanAsync(pc), await TreeWalker.ScanAsync(smc), new SyncOptions());
        var firstReport = await Run(firstPlan, pc, smc);
        Assert.Equal("B", Assert.Single(firstReport.Failures).Path);
        Assert.True(smc.Has("A"));
        Assert.False(smc.Has("B"));

        smc.Fault = null;
        var retryPlan = SyncPlanner.PlanSync(
            SyncMode.Union, await TreeWalker.ScanAsync(pc), await TreeWalker.ScanAsync(smc), new SyncOptions(SkipSameSize: true));
        Assert.Equal(["B"], retryPlan.Steps.OfType<CopyStep>().Select(step => step.Path));
        await Run(retryPlan, pc, smc);

        Assert.Equal(["write A", "write B"], smc.Calls);
        Assert.True(SyncPlanner.PlanSync(
            SyncMode.Union, await TreeWalker.ScanAsync(pc), await TreeWalker.ScanAsync(smc), new SyncOptions(SkipSameSize: true)).IsEmpty);
    }

    [Fact]
    public async Task Rerun_AfterPossibleLoss_RestoresTheSmcFile()
    {
        var pc = new MemoryStore(replaces: true).File("A", 5);
        var smc = new MemoryStore(replaces: false, free: 100).File("A", 3);
        smc.Fault = (operation, path) => operation == "write" && path == "A" ? new IOException("put failed") : null;
        var plan = SyncPlanner.PlanSync(SyncMode.MirrorToSmc, await TreeWalker.ScanAsync(pc), await TreeWalker.ScanAsync(smc), new SyncOptions());

        var firstReport = await Run(plan, pc, smc);
        Assert.Equal("A", Assert.Single(firstReport.Lost).Path);
        Assert.False(smc.Has("A"));

        smc.Fault = null;
        var retryPlan = SyncPlanner.PlanSync(SyncMode.MirrorToSmc, await TreeWalker.ScanAsync(pc), await TreeWalker.ScanAsync(smc), new SyncOptions());
        await Run(retryPlan, pc, smc);

        Assert.Equal(5, smc.SizeOf("A"));
        Assert.True(SyncPlanner.PlanSync(
            SyncMode.MirrorToSmc, await TreeWalker.ScanAsync(pc), await TreeWalker.ScanAsync(smc), new SyncOptions(SkipSameSize: true)).IsEmpty);
    }

    private static async Task WithSeed(int seed, Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception exception)
        {
            throw new XunitException($"seed={seed}: {exception}");
        }
    }

    private static (MemoryStore Pc, MemoryStore Smc) CreateStores(Random random)
    {
        var pc = new MemoryStore(replaces: true);
        var smc = new MemoryStore(replaces: false);
        var hasSharedEqualFile = random.Next(4) == 0;
        if (hasSharedEqualFile)
        {
            var size = random.Next(1, 21);
            pc.File("A", size);
            smc.File("A", size);
        }

        AddChildren(random, pc, smc, "", 0, pcParent: true, smcParent: true, excludeRootA: hasSharedEqualFile);
        return (pc, smc);
    }

    private static void AddChildren(
        Random random, MemoryStore pc, MemoryStore smc, string parent, int depth,
        bool pcParent, bool smcParent, bool excludeRootA = false)
    {
        if (depth == 3)
            return;

        var names = Names.Where(name => !excludeRootA || name != "A").ToArray();
        Shuffle(random, names);
        var count = random.Next(0, Math.Min(5, names.Length) + 1);
        for (var index = 0; index < count; index++)
        {
            var name = names[index];
            var isDirectory = depth < 2 && !name.Contains('.') && random.Next(100) < 40;
            var inPc = pcParent && random.Next(100) < 68;
            var inSmc = smcParent && random.Next(100) < 68;
            if (!inPc && !inSmc)
                continue;

            var path = parent.Length == 0 ? name : $"{parent}\\{name}";
            if (isDirectory)
            {
                if (inPc)
                    pc.Dir(path);
                if (inSmc)
                    smc.Dir(path);
                AddChildren(random, pc, smc, path, depth + 1, inPc, inSmc);
                continue;
            }

            var pcSize = random.Next(1, 21);
            var sameSize = inPc && inSmc && random.Next(4) == 0;
            var smcSize = sameSize ? pcSize : random.Next(1, 21);
            if (inPc)
                pc.File(path, pcSize);
            if (inSmc)
                smc.File(path, smcSize);
        }
    }

    private static void Shuffle(Random random, string[] values)
    {
        for (var index = values.Length - 1; index > 0; index--)
        {
            var other = random.Next(index + 1);
            (values[index], values[other]) = (values[other], values[index]);
        }
    }

    private static async Task<SyncReport> Run(SyncPlan plan, MemoryStore pc, MemoryStore smc) =>
        await new SyncRunner(pc, smc).RunAsync(plan, new DirectionResolver(), null, _ => { }, CancellationToken.None);

    private static void AssertMirrorSourceEmptyGuard(SyncMode mode, SyncTree pc, SyncTree smc, int seed)
    {
        var source = mode == SyncMode.MirrorToSmc ? pc : smc;
        var target = mode == SyncMode.MirrorToSmc ? smc : pc;
        Assert.DoesNotContain(source.Nodes, node => !node.IsDirectory);
        Assert.Contains(target.Nodes, node => !source.TryGet(node.Path, out _));
        Assert.True(target.Nodes.Any(), $"seed={seed}; mode={mode}; refused target had nothing to delete.");
    }

    private static void AssertTreesEqual(SyncTree pc, SyncTree smc, int seed, SyncMode mode)
    {
        var pcNodes = pc.Nodes.ToDictionary(node => node.Path, StringComparer.OrdinalIgnoreCase);
        var smcNodes = smc.Nodes.ToDictionary(node => node.Path, StringComparer.OrdinalIgnoreCase);
        Assert.True(pcNodes.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(smcNodes.Keys),
            $"seed={seed}; mode={mode}; path sets differ.");
        foreach (var (path, node) in pcNodes)
        {
            var other = smcNodes[path];
            Assert.True(node.IsDirectory == other.IsDirectory && node.Size == other.Size,
                $"seed={seed}; mode={mode}; sizes or kinds differ at {path}.");
        }
    }

    private static IReadOnlyList<(Side Side, string Path, int Size)> SourceFiles(SyncPlan plan)
    {
        var files = new List<(Side Side, string Path, int Size)>();
        foreach (var step in plan.Steps)
        {
            switch (step)
            {
                case CopyStep copy:
                    files.Add((copy.From, copy.SourcePath, checked((int)copy.Size)));
                    break;
                case ConflictStep conflict:
                    var side = conflict.Direction switch
                    {
                        SyncDirection.PcToSmc => Side.Pc,
                        SyncDirection.SmcToPc => Side.Smc,
                        _ => Side.Pc,
                    };
                    files.Add(side == Side.Pc
                        ? (Side.Pc, conflict.PcPath, checked((int)conflict.PcSize))
                        : (Side.Smc, conflict.SmcPath, checked((int)conflict.SmcSize)));
                    break;
            }
        }
        return files;
    }

    private static int SmcMutationCount(SyncPlan plan, SyncMode mode)
    {
        var count = 0;
        foreach (var step in plan.Steps)
            count += step switch
            {
                MakeDirectoryStep { On: Side.Smc } => 1,
                DeleteStep { On: Side.Smc } => 1,
                CopyStep { From: Side.Pc } => 1,
                ConflictStep conflict when conflict.Direction == SyncDirection.PcToSmc ||
                    conflict.Direction is null && mode == SyncMode.Union => 2,
                _ => 0,
            };
        return count;
    }

    private sealed class DirectionResolver : IConflictResolver
    {
        public Task<ConflictAnswer> ResolveAsync(ConflictInfo conflict, CancellationToken ct)
        {
            var choice = conflict.Step.Direction switch
            {
                SyncDirection.PcToSmc => ConflictChoice.UsePc,
                SyncDirection.SmcToPc => ConflictChoice.UseSmc,
                _ => ConflictChoice.UsePc,
            };
            return Task.FromResult(new ConflictAnswer(choice));
        }
    }
}
