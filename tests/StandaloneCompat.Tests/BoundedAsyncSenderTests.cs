using System.Collections.Concurrent;
using System.Diagnostics;

using Microsoft.VisualStudio.TestTools.UnitTesting;
using MouseWithoutBorders.Standalone;

namespace StandaloneCompat.Tests;

[TestClass]
public sealed class BoundedAsyncSenderTests
{
    [TestMethod]
    public void EnqueueDoesNotWaitForBlockedSendAndCoalescesMovement()
    {
        using var release = new ManualResetEventSlim();
        using var started = new ManualResetEventSlim();
        var sent = new ConcurrentQueue<int>();
        using var sender = new BoundedAsyncSender<int>(4, value => value > 0, value =>
        {
            started.Set();
            release.Wait(TimeSpan.FromSeconds(5));
            sent.Enqueue(value);
        }, ex => Assert.Fail(ex.ToString()), "sender-test");

        Assert.AreEqual(EnqueueResult.Enqueued, sender.TryEnqueue(1));
        Assert.IsTrue(started.Wait(TimeSpan.FromSeconds(2)));

        var stopwatch = Stopwatch.StartNew();
        Assert.AreEqual(EnqueueResult.Enqueued, sender.TryEnqueue(2));
        Assert.AreEqual(EnqueueResult.Coalesced, sender.TryEnqueue(3));
        stopwatch.Stop();

        Assert.IsTrue(stopwatch.ElapsedMilliseconds < 100);
        release.Set();
        Assert.IsTrue(SpinWait.SpinUntil(() => sent.Count == 2, TimeSpan.FromSeconds(2)));
        CollectionAssert.AreEqual(new[] { 1, 3 }, sent.ToArray());
    }

    [TestMethod]
    public void FullQueueKeepsFifoAndRejectsNewItems()
    {
        using var release = new ManualResetEventSlim();
        using var started = new ManualResetEventSlim();
        var sent = new ConcurrentQueue<int>();
        using var sender = new BoundedAsyncSender<int>(3, value => value > 0, value =>
        {
            started.Set();
            release.Wait(TimeSpan.FromSeconds(5));
            sent.Enqueue(value);
        }, ex => Assert.Fail(ex.ToString()), "sender-priority-test");

        sender.TryEnqueue(-1);
        Assert.IsTrue(started.Wait(TimeSpan.FromSeconds(2)));
        sender.TryEnqueue(1);
        sender.TryEnqueue(-2);
        sender.TryEnqueue(-3);
        Assert.AreEqual(EnqueueResult.Dropped, sender.TryEnqueue(2));
        Assert.AreEqual(EnqueueResult.Full, sender.TryEnqueue(-4));

        release.Set();
        Assert.IsTrue(SpinWait.SpinUntil(() => sent.Count == 4, TimeSpan.FromSeconds(2)));
        CollectionAssert.AreEqual(new[] { -1, 1, -2, -3 }, sent.ToArray());
    }

    [TestMethod]
    public void SendFailureStopsQueueAndIsReported()
    {
        using var failed = new ManualResetEventSlim();
        Exception? reported = null;
        using var sender = new BoundedAsyncSender<int>(4, _ => false, _ => throw new IOException("network"), ex =>
        {
            reported = ex;
            failed.Set();
        }, "sender-failure-test");

        Assert.AreEqual(EnqueueResult.Enqueued, sender.TryEnqueue(1));
        Assert.IsTrue(failed.Wait(TimeSpan.FromSeconds(2)));
        Assert.IsInstanceOfType<IOException>(reported);
        Assert.AreEqual(EnqueueResult.Stopped, sender.TryEnqueue(2));
    }

    [TestMethod]
    public void MustDeliverItemEvictsCoalescibleItemBeforeUsingReserve()
    {
        using var release = new ManualResetEventSlim();
        using var started = new ManualResetEventSlim();
        var sent = new ConcurrentQueue<int>();
        using var sender = new BoundedAsyncSender<int>(4, value => value > 0, value =>
        {
            started.Set();
            release.Wait(TimeSpan.FromSeconds(5));
            sent.Enqueue(value);
        }, ex => Assert.Fail(ex.ToString()), "sender-reserve-test", value => value < 0);

        sender.TryEnqueue(1);
        Assert.IsTrue(started.Wait(TimeSpan.FromSeconds(2)));
        sender.TryEnqueue(2);
        sender.TryEnqueue(-1);
        sender.TryEnqueue(-2);
        sender.TryEnqueue(-3);
        Assert.AreEqual(EnqueueResult.Enqueued, sender.TryEnqueue(-4));

        release.Set();
        Assert.IsTrue(SpinWait.SpinUntil(() => sent.Count == 5, TimeSpan.FromSeconds(2)));
        CollectionAssert.AreEqual(new[] { 1, -1, -2, -3, -4 }, sent.ToArray());
    }

    [TestMethod]
    public void MustDeliverItemEvictsMovementAndLaterMovementIsDropped()
    {
        using var release = new ManualResetEventSlim();
        using var started = new ManualResetEventSlim();
        var sent = new ConcurrentQueue<int>();
        using var sender = new BoundedAsyncSender<int>(4, _ => false, value =>
        {
            started.Set();
            release.Wait(TimeSpan.FromSeconds(5));
            sent.Enqueue(value);
        }, ex => Assert.Fail(ex.ToString()), "sender-eviction-test", value => value < 0, value => value > 0);

        sender.TryEnqueue(100);
        Assert.IsTrue(started.Wait(TimeSpan.FromSeconds(2)));
        sender.TryEnqueue(1);
        sender.TryEnqueue(2);
        sender.TryEnqueue(3);
        sender.TryEnqueue(4);
        Assert.AreEqual(EnqueueResult.Enqueued, sender.TryEnqueue(-1));
        Assert.AreEqual(EnqueueResult.Dropped, sender.TryEnqueue(5));

        release.Set();
        Assert.IsTrue(SpinWait.SpinUntil(() => sent.Count == 5, TimeSpan.FromSeconds(2)));
        CollectionAssert.AreEqual(new[] { 100, 2, 3, 4, -1 }, sent.ToArray());
    }

    [TestMethod]
    public void CriticalPacketsKeepFifoAndUseFiniteReserve()
    {
        using var release = new ManualResetEventSlim();
        using var started = new ManualResetEventSlim();
        var sent = new ConcurrentQueue<int>();
        using var sender = new BoundedAsyncSender<int>(4, _ => false, value =>
        {
            started.Set();
            release.Wait(TimeSpan.FromSeconds(5));
            sent.Enqueue(value);
        }, ex => Assert.Fail(ex.ToString()), "sender-critical-test", _ => true, _ => false);

        Assert.AreEqual(EnqueueResult.Enqueued, sender.TryEnqueue(0));
        Assert.IsTrue(started.Wait(TimeSpan.FromSeconds(2)));
        Assert.AreEqual(EnqueueResult.Enqueued, sender.TryEnqueue(1));
        Assert.AreEqual(EnqueueResult.Enqueued, sender.TryEnqueue(2));
        Assert.AreEqual(EnqueueResult.Enqueued, sender.TryEnqueue(3));
        Assert.AreEqual(EnqueueResult.Enqueued, sender.TryEnqueue(4));
        Assert.AreEqual(EnqueueResult.Enqueued, sender.TryEnqueue(5));
        Assert.AreEqual(EnqueueResult.Full, sender.TryEnqueue(6));

        release.Set();
        Assert.IsTrue(SpinWait.SpinUntil(() => sent.Count == 6, TimeSpan.FromSeconds(2)));
        CollectionAssert.AreEqual(new[] { 0, 1, 2, 3, 4, 5 }, sent.ToArray());
    }

}
