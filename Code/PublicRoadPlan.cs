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
    public readonly LaneKind[] Sources, Targets;
    public PublicRoadMovement(int source, int target, double angle, LaneKind[] sources, LaneKind[] targets)
    { Source = source; Target = target; Angle = angle; Sources = sources; Targets = targets; }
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
        var result = new List<LaneAssignment>();
        foreach (LaneKind kind in new[] { LaneKind.General, LaneKind.Bus })
        {
            var specs = new List<MovementSpec>();
            var maps = new List<(int Movement, int[] Sources, int[] Targets)>();
            for (int i = 0; i < movements.Count; i++)
            {
                var m = movements[i];
                int[] from = Indices(m.Sources, kind);
                int[] to = Indices(m.Targets, kind);
                // Bus lane ends: buses use the outgoing general road lanes.
                // General-only approach to bus-only road: permit entry using
                // the destination's native PublicOnly restriction.
                if (to.Length == 0) to = Indices(m.Targets, kind == LaneKind.Bus ? LaneKind.General : LaneKind.Bus);
                if (from.Length == 0 || to.Length == 0) continue;
                specs.Add(new MovementSpec(m.Source, m.Target, from.Length, to.Length, m.Angle));
                maps.Add((i, from, to));
            }
            foreach (var pair in JunctionPlan.Build(specs))
            {
                var map = maps[pair.Movement];
                result.Add(new LaneAssignment(map.Movement, map.Sources[pair.Source], map.Targets[pair.Target], pair.Unsafe));
            }
        }
        // Bus lane starts: use the GENERAL lanes already assigned to this
        // direction. Do not retain vanilla's arbitrary unsafe transition paths.
        for (int i = 0; i < movements.Count; i++)
        {
            var m = movements[i];
            if (m.Sources.Any(k => k == LaneKind.Bus) || !m.Targets.Any(k => k == LaneKind.General)) continue;
            int[] busTargets = Indices(m.Targets, LaneKind.Bus);
            if (busTargets.Length == 0) continue;
            int[] assigned = result.Where(p => p.Movement == i && m.Sources[p.Source] == LaneKind.General)
                .Select(p => p.Source).Distinct().OrderBy(x => x).ToArray();
            if (assigned.Length == 0) continue;
            // Use the side of the directional band nearest the bus lane, rather
            // than sending every general source into a single bus destination.
            int count = Math.Min(assigned.Length, busTargets.Length);
            bool left = busTargets.Average() < (m.Targets.Length - 1) * 0.5;
            int start = left ? 0 : assigned.Length - count;
            var occupied = new HashSet<int>();
            foreach (var pair in LanePlan.Build(count, busTargets.Length))
                result.Add(new LaneAssignment(i, assigned[start + pair.Source], busTargets[pair.Target], !occupied.Add(pair.Target)));
        }
        return result;
    }

    private static int[] Indices(LaneKind[] lanes, LaneKind kind) =>
        Enumerable.Range(0, lanes.Length).Where(i => lanes[i] == kind).ToArray();
}
