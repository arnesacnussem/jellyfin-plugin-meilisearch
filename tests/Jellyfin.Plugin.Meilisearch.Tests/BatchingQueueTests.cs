using System.Collections.Concurrent;

namespace Jellyfin.Plugin.Meilisearch.Tests;

public class BatchingQueueTests
{
    private static readonly TimeSpan Delay = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task SubscribesOnStartAndUnsubscribesOnStop()
    {
        var queue = new TestQueue();

        await queue.StartAsync(CancellationToken.None);
        Assert.True(queue.Subscribed);

        await queue.StopAsync(CancellationToken.None);
        Assert.False(queue.Subscribed);
    }

    [Fact]
    public async Task MergesDuplicatesIntoOneBatch()
    {
        // Queued before the worker starts, so a slow test thread cannot split them into two batches.
        var queue = new TestQueue();
        queue.Add(1);
        queue.Add(2);
        queue.Add(1);
        queue.Add(3);

        await queue.StartAsync(CancellationToken.None);
        await queue.StopAsync(CancellationToken.None).WaitAsync(Timeout, TestContext.Current.CancellationToken);

        var batch = Assert.Single(queue.Batches);
        Assert.Equal([1, 2, 3], batch.Order());
    }

    [Fact]
    public async Task HandsOnQueuedItemsWhenStopped()
    {
        var queue = new TestQueue(TimeSpan.FromMilliseconds(500));
        await queue.StartAsync(CancellationToken.None);

        queue.Add(7);
        await queue.StopAsync(CancellationToken.None).WaitAsync(Timeout, TestContext.Current.CancellationToken);

        Assert.Equal([7], Assert.Single(queue.Batches));
    }

    [Fact]
    public async Task SplitsLargeBatches()
    {
        // Queued before the worker starts, so the batches are cut by size alone, not by when items arrive.
        var queue = new TestQueue();
        foreach (var i in Enumerable.Range(0, 5001))
        {
            queue.Add(i);
        }

        await queue.StartAsync(CancellationToken.None);
        await queue.StopAsync(CancellationToken.None).WaitAsync(Timeout, TestContext.Current.CancellationToken);

        Assert.Equal([5000, 1], queue.Batches.Select(b => b.Length));
    }

    [Fact]
    public async Task ReportsAFailedBatchAndGoesOn()
    {
        var firstBatchFailed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var queue = new TestQueue(process: _ =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                firstBatchFailed.SetResult();
                throw new InvalidOperationException("Meilisearch is not connected");
            }

            return Task.CompletedTask;
        });
        await queue.StartAsync(CancellationToken.None);

        queue.Add(1);
        await firstBatchFailed.Task.WaitAsync(Timeout, TestContext.Current.CancellationToken);
        queue.Add(2);
        await queue.StopAsync(CancellationToken.None).WaitAsync(Timeout, TestContext.Current.CancellationToken);

        var failure = Assert.Single(queue.Failures);
        Assert.Equal([1], failure.Batch);
        Assert.IsType<InvalidOperationException>(failure.Error);
        Assert.Equal([2], Assert.Single(queue.Batches));
    }

    private sealed class TestQueue(TimeSpan? delay = null, Func<IReadOnlyCollection<int>, Task>? process = null)
        : BatchingQueue<int>(delay ?? Delay)
    {
        public ConcurrentQueue<int[]> Batches { get; } = new();

        public ConcurrentQueue<(int[] Batch, Exception Error)> Failures { get; } = new();

        public bool Subscribed { get; private set; }

        public void Add(int item) => Enqueue(item);

        protected override void Subscribe() => Subscribed = true;

        protected override void Unsubscribe() => Subscribed = false;

        protected override async Task ProcessBatchAsync(IReadOnlyCollection<int> batch)
        {
            if (process != null)
            {
                await process(batch);
            }

            Batches.Enqueue([.. batch]);
        }

        protected override void OnBatchFailed(IReadOnlyCollection<int> batch, Exception exception)
            => Failures.Enqueue(([.. batch], exception));
    }
}
