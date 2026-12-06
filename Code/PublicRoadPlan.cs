using System;
using System.Collections.Generic;

namespace AutoLaneBalance;

// Lane arrays are in driving-direction order, including both general and bus
// lanes. Movement legality comes from the native road graph, not its arbitrary
// assignment of a particular bus lane to a turn.
public sealed class PublicRoadMovement
{
    public readonly int Source, Target;
    public readonly double Angle;
    public readonly bool ShareFractional, ExclusiveLeft;
    public readonly LaneKind[] Sources, Targets;
    public PublicRoadMovement(int source, int target, double angle, LaneKind[] sources, LaneKind[] targets, bool shareFractional = false, bool exclusiveLeft = false)
    { Source = source; Target = target; Angle = angle; Sources = sources; Targets = targets; ShareFractional = shareFractional; ExclusiveLeft = exclusiveLeft; }
}

public static class PublicRoadPlan
{
    public static bool IsMotorRoad(LaneKind kind) => kind == LaneKind.General || kind == LaneKind.Bus;

    public static List<LaneAssignment> Build(IReadOnlyList<PublicRoadMovement> movements)
    {
        if (movements == null) throw new ArgumentNullException(nameof(movements));
        var specs = new MovementSpec[movements.Count];
        bool hasBusSource = false;
        for (int i = 0; i < movements.Count; i++)
        {
            var m = movements[i];
            Validate(m.Sources); Validate(m.Targets);
            foreach (var kind in m.Sources) if (kind == LaneKind.Bus) hasBusSource = true;
            specs[i] = new MovementSpec(m.Source, m.Target, m.Sources.Length, m.Targets.Length, m.Angle, m.ShareFractional, m.ExclusiveLeft);
        }
        var result = JunctionPlan.Build(specs);
        if (!hasBusSource) return result;
        var indices = new Dictionary<(int, int, int), int>(result.Count);
        for (int i = 0; i < result.Count; i++)
        {
            var p = result[i];
            indices.Add((p.Movement, p.Source, p.Target), i);
        }

        // Then add bus paths. Nothing is removed from the ordinary plan.
        for (int i = 0; i < movements.Count; i++)
        {
            var m = movements[i];
            int[] from = Indices(m.Sources, LaneKind.Bus);
            if (from.Length == 0) continue;
            int[] to = Indices(m.Targets, LaneKind.Bus);
            if (to.Length == 0) to = Indices(m.Targets, LaneKind.General);
            int pairs = Math.Max(from.Length, to.Length), previousTarget = -1;
            for (int j = 0; j < pairs; j++)
            {
                var pair = LanePlan.PairAt(j, from.Length, to.Length, pairs);
                int target = to[pair.Target];
                var path = new LaneAssignment(i, from[pair.Source], target, target == previousTarget);
                previousTarget = target;
                var key = (i, path.Source, path.Target);
                if (indices.TryGetValue(key, out int existing))
                {
                    // Keep a primary connection primary when the plans overlap.
                    if (result[existing].Unsafe && !path.Unsafe) result[existing] = path;
                }
                else
                {
                    indices.Add(key, result.Count);
                    result.Add(path);
                }
            }
        }
        return result;
    }

    private static void Validate(LaneKind[] lanes)
    {
        if (lanes == null || lanes.Length == 0) throw new ArgumentException("Invalid motor-road endpoints.");
        foreach (var kind in lanes)
            if (!IsMotorRoad(kind)) throw new ArgumentException("Invalid motor-road endpoints.");
    }

    private static int[] Indices(LaneKind[] lanes, LaneKind kind)
    {
        int count = 0;
        foreach (var lane in lanes) if (lane == kind) count++;
        if (count == 0) return Array.Empty<int>();
        var result = new int[count];
        for (int i = 0, index = 0; i < lanes.Length; i++) if (lanes[i] == kind) result[index++] = i;
        return result;
    }
}
