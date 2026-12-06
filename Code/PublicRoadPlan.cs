using System;
using System.Collections.Generic;
using System.Linq;

namespace AutoLaneBalance;

// Lane arrays are in driving-direction order, including both general and bus
// lanes. Movement legality comes from the native road graph, not its arbitrary
// assignment of a particular bus lane to a turn.
public sealed class PublicRoadMovement
{
    public readonly int Source, Target;
    public readonly double Angle;
    public readonly bool ShareFractional;
    public readonly LaneKind[] Sources, Targets;
    public PublicRoadMovement(int source, int target, double angle, LaneKind[] sources, LaneKind[] targets, bool shareFractional = false)
    { Source = source; Target = target; Angle = angle; Sources = sources; Targets = targets; ShareFractional = shareFractional; }
}

public static class PublicRoadPlan
{
    public static bool IsMotorRoad(LaneKind kind) => kind == LaneKind.General || kind == LaneKind.Bus;

    public static List<LaneAssignment> Build(IReadOnlyList<PublicRoadMovement> movements)
    {
        if (movements == null) throw new ArgumentNullException(nameof(movements));
        foreach (var m in movements)
            if (m.Sources == null || m.Targets == null || m.Sources.Length == 0 || m.Targets.Length == 0 ||
                m.Sources.Any(k => !IsMotorRoad(k)) || m.Targets.Any(k => !IsMotorRoad(k)))
                throw new ArgumentException("Invalid motor-road endpoints.", nameof(movements));
        // First use exactly the ordinary full-width plan, ignoring bus flags.
        // Bus designation must never move the straight/turn bands or remove a
        // normal connection to any destination lane.
        var specs = movements.Select(m => new MovementSpec(m.Source, m.Target,
            m.Sources.Length, m.Targets.Length, m.Angle, m.ShareFractional)).ToArray();
        var result = JunctionPlan.Build(specs);
        var indices = new Dictionary<(int, int, int), int>();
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
            var occupied = new HashSet<int>();
            foreach (var pair in LanePlan.Build(from.Length, to.Length))
            {
                var path = new LaneAssignment(i, from[pair.Source], to[pair.Target], !occupied.Add(pair.Target));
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

    private static int[] Indices(LaneKind[] lanes, LaneKind kind) =>
        Enumerable.Range(0, lanes.Length).Where(i => lanes[i] == kind).ToArray();
}
