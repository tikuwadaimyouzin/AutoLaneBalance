using System;
using System.Collections.Generic;
namespace AutoLaneBalance;

// Authorization is valid for one confirmed road-tool Apply transaction only.
internal sealed class RoadCommitGate<T> where T : IEquatable<T>
{
    private readonly HashSet<T> automatic = new();
    private int frame;
    private bool active;
    internal void Begin(int currentFrame, bool roadApply)
    { automatic.Clear(); frame = currentFrame; active = roadApply; }
    internal void AuthorizeAutomatic(T node, bool snapshotMatches)
    { if (active && snapshotMatches) automatic.Add(node); }
    internal bool IsCommit(int currentFrame) => active && frame == currentFrame;
    internal bool ConsumeAutomatic(T node, int currentFrame, bool applied) =>
        applied && IsCommit(currentFrame) && automatic.Remove(node);
    internal void Clear() { automatic.Clear(); active = false; }
}
