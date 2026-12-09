using GP32.Link.Core.Sync;
using Xunit;

namespace GP32.Link.Tests;

public class SyncPlanTests
{
    [Fact]
    public void MutatingSourceListDoesNotChangePlanSteps()
    {
        var source = new List<SyncStep> { new CopyStep("A", "A", Side.Pc, 1) };

        var plan = new SyncPlan(source);
        source.Add(new CopyStep("B", "B", Side.Pc, 2));

        Assert.Single(plan.Steps);
    }

    [Fact]
    public void MutatingSourceArrayDoesNotChangePlanSteps()
    {
        SyncStep[] source = [new CopyStep("A", "A", Side.Pc, 1)];

        var plan = new SyncPlan(source);
        source[0] = new CopyStep("B", "B", Side.Pc, 2);

        Assert.Equal("A", Assert.IsType<CopyStep>(Assert.Single(plan.Steps)).Path);
    }

    [Fact]
    public void StepsIsNotExposedAsAMutableListOrArray()
    {
        var plan = new SyncPlan([new CopyStep("A", "A", Side.Pc, 1)]);

        Assert.False(plan.Steps is List<SyncStep>);
        Assert.False(plan.Steps is SyncStep[]);
    }

    [Fact]
    public void CountsAndIsEmptyRetainTheirMeaning()
    {
        var empty = new SyncPlan([]);
        var noAction = new SyncPlan(
        [
            new SkipStep("A", SkipReason.Kept),
            new IgnoreStep("B", IgnoreReason.NotValidOnPc)
        ]);
        var plan = new SyncPlan(
        [
            new CopyStep("A", "A", Side.Pc, 1),
            new ConflictStep("B", "B", "B", 1, 2, null, null),
            new SkipStep("C", SkipReason.SameSize),
            new IgnoreStep("D", IgnoreReason.NotDos83),
            new MakeDirectoryStep("E", Side.Pc),
            new DeleteStep("F", Side.Pc, false, false, 1, 0, 3)
        ]);

        Assert.True(empty.IsEmpty);
        Assert.True(noAction.IsEmpty);
        Assert.Equal((1, 1), (noAction.Skips, noAction.Ignores));
        Assert.False(plan.IsEmpty);
        Assert.Equal((1, 1, 1, 1, 1, 1, 0),
            (plan.Copies, plan.Conflicts, plan.Skips, plan.Ignores, plan.MakeDirectories,
                plan.FilesToDelete, plan.DirectoriesToDelete));
        Assert.True(plan.HasDeletions);
    }
}
