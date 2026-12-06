using System.Collections.Generic;

namespace AutoLaneBalance;

// One explicit request, one finite snapshot, no retries or replenishment.
// Finishing/cancelling keeps the latch. City load, restart or re-enabling resets it.
internal sealed class VanillaRestoreQueue<T>
{
    private readonly Queue<T> pending = new();
    internal bool Used { get; private set; }
    internal bool Requested { get; private set; }
    internal int Count => pending.Count;
    internal bool CanRequest(bool cityLoaded, bool automaticEnabled) => cityLoaded && !automaticEnabled && !Used;
    internal void Request(bool cityLoaded, bool automaticEnabled)
    {
        if (!CanRequest(cityLoaded, automaticEnabled)) return;
        Used = true;
        Requested = true;
    }
    internal bool Begin(IEnumerable<T> snapshot)
    {
        if (!Requested) return false;
        Requested = false;
        foreach (var node in snapshot) pending.Enqueue(node);
        return true;
    }
    internal bool TryTake(out T node)
    {
        if (pending.Count == 0) { node = default; return false; }
        node = pending.Dequeue();
        return true;
    }
    internal void Cancel() { Requested = false; pending.Clear(); }
    internal void Reset() { Cancel(); Used = false; }
}
