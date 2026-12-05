using System;

namespace AutoLaneBalance;

internal sealed class SelectedVanillaGate<T> where T : IEquatable<T>
{
    private T target;
    private bool attempted, sawIdleVanilla;
    private int vanillaFrame;
    internal void Clear() { target = default; attempted = sawIdleVanilla = false; }

    internal bool Observe(T selected, bool hasOverrides, bool toolIdle, bool resetPending, int frame)
    {
        if (!selected.Equals(target)) { Clear(); target = selected; }
        if (hasOverrides) { attempted = sawIdleVanilla = false; return false; }
        if (!toolIdle || resetPending) { sawIdleVanilla = false; return false; }
        if (attempted) return false;
        if (!sawIdleVanilla) { sawIdleVanilla = true; vanillaFrame = frame; return false; }
        if (frame == vanillaFrame) return false;
        attempted = true;
        return true;
    }
}
