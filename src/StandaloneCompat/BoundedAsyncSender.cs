// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Threading;

namespace MouseWithoutBorders.Standalone;

public enum EnqueueResult
{
    Enqueued,
    Coalesced,
    Dropped,
    Full,
    Stopped,
}

/// <summary>
/// Sends items on a dedicated worker so low-level input callbacks never wait for I/O.
/// Consecutive coalescible items are replaced with the newest value. Other items
/// retain strict FIFO order.
/// </summary>
public sealed class BoundedAsyncSender<T> : IDisposable
{
    private readonly int capacity;
    private readonly Func<T, bool> isCoalescible;
    private readonly Action<T> send;
    private readonly Action<Exception> onFailure;
    private readonly Func<T, bool> mustDeliver;
    private readonly Func<T, bool> isDroppable;
    private readonly int hardCapacity;
    private readonly LinkedList<Entry> queue = new();
    private readonly LinkedList<Entry> droppableEntries = new();
    private readonly object sync = new();
    private readonly Thread worker;
    private bool stopping;
    private bool faulted;

    private sealed class Entry
    {
        internal T Item;
        internal LinkedListNode<Entry> QueueNode;
        internal LinkedListNode<Entry> DroppableNode;
    }

    public BoundedAsyncSender(int capacity, Func<T, bool> isCoalescible, Action<T> send, Action<Exception> onFailure, string threadName, Func<T, bool> mustDeliver = null, Func<T, bool> isDroppable = null)
    {
        if (capacity < 2)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity));
        }

        this.capacity = capacity;
        this.isCoalescible = isCoalescible ?? throw new ArgumentNullException(nameof(isCoalescible));
        this.send = send ?? throw new ArgumentNullException(nameof(send));
        this.onFailure = onFailure ?? throw new ArgumentNullException(nameof(onFailure));
        this.mustDeliver = mustDeliver ?? (_ => false);
        this.isDroppable = isDroppable ?? isCoalescible;
        hardCapacity = checked(capacity + Math.Min(64, capacity / 4));
        worker = new Thread(Run)
        {
            IsBackground = true,
            Name = threadName,
        };
        worker.Start();
    }

    public EnqueueResult TryEnqueue(T item)
    {
        lock (sync)
        {
            return TryEnqueueCore(item);
        }
    }

    public EnqueueResult Enqueue(T item, int timeoutMilliseconds)
    {
        if (timeoutMilliseconds < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(timeoutMilliseconds));
        }

        long deadline = Environment.TickCount64 + timeoutMilliseconds;
        lock (sync)
        {
            while (true)
            {
                EnqueueResult result = TryEnqueueCore(item);
                if (result != EnqueueResult.Full)
                {
                    return result;
                }

                int remaining = (int)Math.Min(int.MaxValue, Math.Max(0, deadline - Environment.TickCount64));
                if (remaining == 0)
                {
                    return EnqueueResult.Full;
                }

                Monitor.Wait(sync, remaining);
            }
        }
    }

    private EnqueueResult TryEnqueueCore(T item)
    {
        if (stopping || faulted)
        {
            return EnqueueResult.Stopped;
        }

        bool canCoalesce = isCoalescible(item);
        if (canCoalesce && queue.Last is not null && isCoalescible(queue.Last.Value.Item))
        {
            UpdateEntry(queue.Last.Value, item);
            return EnqueueResult.Coalesced;
        }

        if (queue.Count >= capacity)
        {
            if (isDroppable(item))
            {
                return EnqueueResult.Dropped;
            }

            if (mustDeliver(item))
            {
                if (droppableEntries.First is not null)
                {
                    RemoveEntry(droppableEntries.First.Value);
                }
                else if (queue.Count >= hardCapacity)
                {
                    return EnqueueResult.Full;
                }
            }
            else
            {
                return EnqueueResult.Full;
            }
        }

        AddEntry(item);

        Monitor.Pulse(sync);
        return EnqueueResult.Enqueued;
    }

    private void AddEntry(T item)
    {
        var entry = new Entry { Item = item };
        entry.QueueNode = queue.AddLast(entry);
        if (isDroppable(item))
        {
            entry.DroppableNode = droppableEntries.AddLast(entry);
        }

    }

    private void UpdateEntry(Entry entry, T item)
    {
        if (entry.DroppableNode is not null)
        {
            droppableEntries.Remove(entry.DroppableNode);
            entry.DroppableNode = null;
        }

        entry.Item = item;
        if (isDroppable(item))
        {
            entry.DroppableNode = droppableEntries.AddLast(entry);
        }

    }

    private void RemoveEntry(Entry entry)
    {
        queue.Remove(entry.QueueNode);
        if (entry.DroppableNode is not null)
        {
            droppableEntries.Remove(entry.DroppableNode);
        }

    }

    public void Dispose()
    {
        lock (sync)
        {
            stopping = true;
            queue.Clear();
            droppableEntries.Clear();
            Monitor.PulseAll(sync);
        }
    }

    private void Run()
    {
        while (true)
        {
            T item;
            lock (sync)
            {
                while (!stopping && queue.Count == 0)
                {
                    Monitor.Wait(sync);
                }

                if (stopping)
                {
                    return;
                }

                Entry entry = queue.First.Value;
                item = entry.Item;
                RemoveEntry(entry);
                Monitor.PulseAll(sync);
            }

            try
            {
                send(item);
            }
            catch (Exception ex)
            {
                lock (sync)
                {
                    faulted = true;
                    queue.Clear();
                    droppableEntries.Clear();
                    Monitor.PulseAll(sync);
                }

                onFailure(ex);
                return;
            }
        }
    }
}
