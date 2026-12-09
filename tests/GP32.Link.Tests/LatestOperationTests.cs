using System.Collections.Concurrent;
using GP32.Link.Core.Ui;
using Xunit;

namespace GP32.Link.Tests;

public sealed class LatestOperationTests
{
    [Fact]
    public void Begin_SupersedesPreviousTicket()
    {
        var operation = new LatestOperation();

        var first = operation.Begin();
        var second = operation.Begin();

        Assert.False(operation.IsCurrent(first));
        Assert.True(operation.IsCurrent(second));
    }

    [Fact]
    public void Invalidate_MakesCurrentTicketStale()
    {
        var operation = new LatestOperation();
        var ticket = operation.Begin();

        operation.Invalidate();

        Assert.False(operation.IsCurrent(ticket));
    }

    [Fact]
    public void Instances_AreIndependent()
    {
        var first = new LatestOperation();
        var second = new LatestOperation();
        var firstTicket = first.Begin();
        var secondTicket = second.Begin();

        first.Invalidate();

        Assert.False(first.IsCurrent(firstTicket));
        Assert.True(second.IsCurrent(secondTicket));
    }

    [Fact]
    public void ParallelBegin_LeavesExactlyOneTicketCurrent()
    {
        var operation = new LatestOperation();
        var tickets = new ConcurrentBag<long>();

        Parallel.For(0, 1000, _ => tickets.Add(operation.Begin()));

        Assert.Single(tickets, operation.IsCurrent);
    }
}
