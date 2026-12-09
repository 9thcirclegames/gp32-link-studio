using System.Collections.Concurrent;
using GP32.Link.Core.Logging;
using GP32.Link.Core.Protocol;
using Xunit;

namespace GP32.Link.Tests;

public sealed class SessionContextTests
{
    [Fact]
    public async Task ConnectRunAndDisconnectCallbacksAndContinuationsReturnToCallerContext()
    {
        using var context = new PumpingSynchronizationContext();
        var link = new FakeLink();
        var lostLink = new FakeLink();
        var links = new Queue<FakeLink>([link, lostLink]);
        SynchronizationContext? initializeContext = null;
        SynchronizationContext? firstStartedContext = null;
        SynchronizationContext? firstWorkContext = null;
        SynchronizationContext? secondStartedContext = null;
        SynchronizationContext? secondWorkContext = null;
        SynchronizationContext? lostStartedContext = null;
        SynchronizationContext? lostWorkContext = null;
        SynchronizationContext? lastCommandContext = null;
        var initializeCompletionThread = 0;
        var pumpThread = 0;
        var commandCallbackCount = 0;
        var session = new Gp32Session(() => links.Dequeue(), _ =>
        {
            lastCommandContext = SynchronizationContext.Current;
            Interlocked.Increment(ref commandCallbackCount);
            return Task.CompletedTask;
        });

        await context.RunAsync(async () =>
        {
            pumpThread = Environment.CurrentManagedThreadId;
            await session.ConnectAsync(_ =>
            {
                initializeContext = SynchronizationContext.Current;
                return Task.Run(() =>
                {
                    initializeCompletionThread = Environment.CurrentManagedThreadId;
                    return 1;
                });
            }).WaitAsync(TimeSpan.FromSeconds(5));

            var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var first = session.RunAsync(
                LogCommand.Info,
                "",
                _ =>
                {
                    firstWorkContext = SynchronizationContext.Current;
                    firstStarted.SetResult();
                    return releaseFirst.Task.ContinueWith(
                        _ => (1, 1L),
                        CancellationToken.None,
                        TaskContinuationOptions.None,
                        TaskScheduler.Default);
                },
                onStarted: () => firstStartedContext = SynchronizationContext.Current);
            await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var second = session.RunAsync(
                LogCommand.Ls,
                "",
                _ =>
                {
                    secondWorkContext = SynchronizationContext.Current;
                    return Task.Run(() => (1, 1L));
                },
                onStarted: () => secondStartedContext = SynchronizationContext.Current);
            Assert.False(second.IsCompleted);
            releaseFirst.SetResult();
            await first.WaitAsync(TimeSpan.FromSeconds(5));
            await second.WaitAsync(TimeSpan.FromSeconds(5));

            await session.DisconnectAsync().WaitAsync(TimeSpan.FromSeconds(5));
            await session.ConnectAsync(_ => Task.FromResult(1)).WaitAsync(TimeSpan.FromSeconds(5));
            lostLink.Transport.ThrowOnRead(UsbLinkException.FromWin32("read", 1167));
            var lost = session.RunAsync(
                LogCommand.Info,
                "",
                protocol =>
                {
                    lostWorkContext = SynchronizationContext.Current;
                    return Task.Run(() =>
                    {
                        protocol.GetInfo();
                        return (0, 0L);
                    });
                },
                onStarted: () => lostStartedContext = SynchronizationContext.Current);
            await Assert.ThrowsAsync<Gp32SessionException>(() => lost.WaitAsync(TimeSpan.FromSeconds(5)));
            await session.DisconnectAsync().WaitAsync(TimeSpan.FromSeconds(5));
        }).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Same(context, initializeContext);
        Assert.Same(context, firstStartedContext);
        Assert.Same(context, firstWorkContext);
        Assert.Same(context, secondStartedContext);
        Assert.Same(context, secondWorkContext);
        Assert.Same(context, lostStartedContext);
        Assert.Same(context, lostWorkContext);
        Assert.Same(context, lastCommandContext);
        Assert.Equal(3, commandCallbackCount);
        Assert.NotEqual(pumpThread, initializeCompletionThread);
        Assert.NotEqual(pumpThread, link.EndLinkModeThreadId);
        Assert.NotEqual(pumpThread, link.DisposeThreadId);
        Assert.NotEqual(pumpThread, lostLink.DisposeThreadId);
    }

    [Fact]
    public async Task CancellationAfterQueueGrantButBeforeContinuationDoesNotStartWork()
    {
        using var context = new PumpingSynchronizationContext();
        var session = new Gp32Session(() => new FakeLink());

        await context.RunAsync(async () =>
        {
            await session.ConnectAsync(_ => Task.FromResult(0)).WaitAsync(TimeSpan.FromSeconds(5));
            var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseFirst = new TaskCompletionSource();
            var first = session.RunAsync(LogCommand.Info, "", async _ =>
            {
                firstStarted.SetResult();
                await releaseFirst.Task;
                return (0, 0L);
            });
            await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

            using var cancellation = new CancellationTokenSource();
            var cancelledWorkRan = false;
            var cancelled = session.RunAsync(LogCommand.Ls, "", _ =>
            {
                cancelledWorkRan = true;
                return Task.FromResult((0, 0L));
            }, ct: cancellation.Token);

            context.BeforePost = cancellation.Cancel;
            releaseFirst.SetResult();
            await first.WaitAsync(TimeSpan.FromSeconds(5));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled.WaitAsync(TimeSpan.FromSeconds(5)));

            Assert.False(cancelledWorkRan);
            Assert.Equal(0, await session.RunAsync(LogCommand.Info, "", _ => Task.FromResult((0, 0L)))
                .WaitAsync(TimeSpan.FromSeconds(5)));
        }).WaitAsync(TimeSpan.FromSeconds(5));
    }

    private sealed class PumpingSynchronizationContext : SynchronizationContext, IDisposable
    {
        private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = new();
        private readonly ManualResetEventSlim _started = new();
        private readonly Thread _thread;
        private Action? _beforePost;

        public PumpingSynchronizationContext()
        {
            _thread = new Thread(Pump) { IsBackground = true };
            _thread.Start();
            Assert.True(_started.Wait(TimeSpan.FromSeconds(5)));
        }

        public Action? BeforePost
        {
            get => _beforePost;
            set => _beforePost = value;
        }

        public override void Post(SendOrPostCallback callback, object? state)
        {
            Interlocked.Exchange(ref _beforePost, null)?.Invoke();
            _queue.Add((callback, state));
        }

        public Task RunAsync(Func<Task> action)
        {
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Post(async _ =>
            {
                try
                {
                    await action();
                    completion.SetResult();
                }
                catch (Exception exception)
                {
                    completion.SetException(exception);
                }
            }, null);
            return completion.Task;
        }

        public void Dispose()
        {
            _queue.CompleteAdding();
            Assert.True(_thread.Join(TimeSpan.FromSeconds(5)));
            _started.Dispose();
            _queue.Dispose();
        }

        private void Pump()
        {
            SetSynchronizationContext(this);
            _started.Set();
            foreach (var (callback, state) in _queue.GetConsumingEnumerable())
                callback(state);
            SetSynchronizationContext(null);
        }
    }
}
