using System;
using System.Collections.Generic;
namespace AutoLaneBalance;
public readonly struct LanePair
{
    public readonly int Source, Target;
    public LanePair(int source, int target) { Source = source; Target = target; }
}
public static class LanePlan
{
    // Traffic stores the low byte of a PathNode lane index: 0 through 255.
    public const int MaxLanes = 256;
    // Endpoints are sorted left-to-right in driving direction. Every lane gets
    // at least one monotone connection, without an all-to-all fanout.
    public static List<LanePair> Build(int sources, int targets)
    {
        if (sources < 1 || targets < 1 || sources > MaxLanes || targets > MaxLanes) throw new ArgumentOutOfRangeException();
        int count = Math.Max(sources, targets);
        var result = new List<LanePair>(count);
        for (int i = 0; i < count; i++) result.Add(new LanePair(i * sources / count, i * targets / count));
        return result;
    }
}
