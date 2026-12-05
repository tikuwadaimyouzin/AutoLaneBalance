using System;
using System.Collections.Generic;

namespace AutoLaneBalance;

// Dirty-event-driven debounce. Frames without road events never scan the city.
internal sealed class SettledNodeQueue<T> where T : IEquatable<T>
{
    private readonly Queue<T> order = new();
    private readonly Dictionary<T, long> due = new();
    internal int Count => due.Count;
    internal bool Mark(T node, long frame, int delay = RoadUpdatePolicy.SettleFrames)
    {
        bool added = !due.ContainsKey(node);
        if (added) order.Enqueue(node);
        long ready = frame + delay;
        if (!due.TryGetValue(node, out long previous) || ready > previous) due[node] = ready;
        return added;
    }
    internal bool TryTake(long frame, out T node)
    {
        int count = order.Count;
        while (count-- > 0)
        {
            T candidate = order.Dequeue();
            if (due[candidate] > frame) { order.Enqueue(candidate); continue; }
            due.Remove(candidate);
            node = candidate;
            return true;
        }
        node = default;
        return false;
    }
    internal void Clear() { order.Clear(); due.Clear(); }
}
