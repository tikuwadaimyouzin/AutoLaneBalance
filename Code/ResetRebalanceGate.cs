using System;

namespace AutoLaneBalance;

// Tracks a committed reset action, not its UI hover preview. No ECS/UI mutation.
internal sealed class ResetRebalanceGate<T> where T : IEquatable<T>
{
    private T target;
    private bool pending, sawVanilla;
    private int vanillaFrame;
    internal bool Pending => pending;

    internal void Clear() { target = default; pending = sawVanilla = false; }

    internal bool Observe(T selected, bool resetAction, bool hasCustomConnections, bool toolIdle, int frame)
    {
        if (!selected.Equals(target)) { Clear(); target = selected; }
        if (resetAction && !pending) { pending = true; sawVanilla = false; }
        if (!pending) return false;
        if (hasCustomConnections)
        {
            // A failed reset, another quick action or a fresh manual edit wins.
            if (sawVanilla || (toolIdle && !resetAction)) pending = false;
            return false;
        }
        if (!sawVanilla) { sawVanilla = true; vanillaFrame = frame; return false; }
        // Let Traffic regenerate vanilla lanes once before reading their geometry.
        if (!toolIdle || resetAction || vanillaFrame == frame) return false;
        pending = false;
        return true;
    }
}
