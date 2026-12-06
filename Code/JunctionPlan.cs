using System;
using System.Collections.Generic;
using System.Linq;

namespace AutoLaneBalance;

public readonly struct MovementSpec
{
    public readonly int Source, Target, SourceLanes, TargetLanes;
    // Positive = left, zero = straight, negative = right, in radians.
    public readonly double Angle;
    public MovementSpec(int source, int target, int sourceLanes, int targetLanes, double angle)
    { Source = source; Target = target; SourceLanes = sourceLanes; TargetLanes = targetLanes; Angle = angle; }
}

public readonly struct LaneAssignment
{
    public readonly int Movement, Source, Target;
    public readonly bool Unsafe;
    public LaneAssignment(int movement, int source, int target, bool unsafeConnection)
    { Movement = movement; Source = source; Target = target; Unsafe = unsafeConnection; }
}

public static class JunctionPlan
{
    public static double TurnAngle(double incomingX, double incomingZ, double outgoingX, double outgoingZ) =>
        Math.Atan2(incomingX * outgoingZ - incomingZ * outgoingX, incomingX * outgoingX + incomingZ * outgoingZ);

    private readonly struct Band
    {
        internal readonly int Start, Count;
        internal Band(int start, int count) { Start = start; Count = count; }
    }

    public static List<LaneAssignment> Build(IReadOnlyList<MovementSpec> movements)
    {
        if (movements == null) throw new ArgumentNullException(nameof(movements));
        var ids = Enumerable.Range(0, movements.Count).ToArray();
        var keys = new HashSet<(int, int)>();
        foreach (var m in movements)
        {
            if (m.SourceLanes < 1 || m.TargetLanes < 1 || m.SourceLanes > LanePlan.MaxLanes || m.TargetLanes > LanePlan.MaxLanes ||
                double.IsNaN(m.Angle) || double.IsInfinity(m.Angle) || Math.Abs(m.Angle) > Math.PI || !keys.Add((m.Source, m.Target)))
                throw new ArgumentException("Invalid or duplicate movement.", nameof(movements));
        }
        var sourceBands = new Band[movements.Count];
        foreach (var group in ids.GroupBy(i => movements[i].Source))
        {
            int lanes = movements[group.First()].SourceLanes;
            if (group.Any(i => movements[i].SourceLanes != lanes)) throw new ArgumentException("Inconsistent source lane count.");
            Allocate(group.ToArray(), lanes, movements, sourceBands);
        }
        foreach (var group in ids.GroupBy(i => movements[i].Target))
        {
            int lanes = movements[group.First()].TargetLanes;
            if (group.Any(i => movements[i].TargetLanes != lanes)) throw new ArgumentException("Inconsistent target lane count.");
        }

        var result = new List<LaneAssignment>();
        // Each movement must reach the WHOLE destination road. Source lanes
        // keep directional roles; destination lanes are not reserved per stream.
        // Unsafe only marks an extra merge within the same movement.
        foreach (int i in ids.OrderBy(i => Math.Abs(movements[i].Angle)).ThenBy(i => movements[i].Source).ThenBy(i => movements[i].Target))
        {
            var a = sourceBands[i];
            var occupiedTargets = new HashSet<int>();
            foreach (var pair in LanePlan.Build(a.Count, movements[i].TargetLanes))
            {
                int target = pair.Target;
                bool merge = !occupiedTargets.Add(target);
                result.Add(new LaneAssignment(i, a.Start + pair.Source, target, merge));
            }
        }
        return result;
    }

    private static void Allocate(int[] group, int lanes, IReadOnlyList<MovementSpec> movements, Band[] bands)
    {
        // Both road sides are ordered left-to-right in their driving direction.
        var ordered = group.OrderByDescending(i => movements[i].Angle).ThenBy(i => movements[i].Source).ThenBy(i => movements[i].Target).ToArray();
        if (lanes < group.Length)
        {
            // Narrow roads must share a lane to preserve every allowed movement.
            for (int j = 0; j < ordered.Length; j++) bands[ordered[j]] = new Band(j * lanes / ordered.Length, 1);
            ShareStraight(ordered, lanes, movements, bands);
            return;
        }
        int baseCount = lanes / group.Length, remainder = lanes % group.Length;
        var extras = new HashSet<int>(group.OrderBy(i => Math.Abs(movements[i].Angle)).ThenBy(i => movements[i].Source)
            .ThenBy(i => movements[i].Target).Take(remainder));
        int start = 0;
        foreach (int i in ordered)
        {
            int count = baseCount + (extras.Contains(i) ? 1 : 0);
            bands[i] = new Band(start, count);
            start += count;
        }
        ShareStraight(ordered, lanes, movements, bands);
    }

    private static void ShareStraight(int[] ordered, int lanes, IReadOnlyList<MovementSpec> movements, Band[] bands)
    {
        if (ordered.Length != 3) return;
        int left = ordered[0], straight = ordered[1], right = ordered[2];
        if (movements[left].Angle <= 0 || movements[right].Angle >= 0 ||
            Math.Abs(movements[straight].Angle) >= Math.Abs(movements[left].Angle) ||
            Math.Abs(movements[straight].Angle) >= Math.Abs(movements[right].Angle)) return;

        if (lanes <= 4)
        {
            // Narrow approaches keep through movement available; outer lanes
            // also turn. One-lane approaches necessarily permit all directions.
            bands[left] = new Band(0, 1);
            bands[straight] = new Band(0, lanes);
            bands[right] = new Band(lanes - 1, 1);
            return;
        }
        // Preserve exclusive outer turn lanes; share each inner boundary with
        // straight. Five lanes need two turn-capable lanes on either side too.
        var l = bands[left]; var r = bands[right];
        if (l.Count == 1) l = new Band(l.Start, 2);
        if (r.Count == 1) r = new Band(r.Start - 1, 2);
        bands[left] = l; bands[right] = r;
        int first = l.Start + l.Count - 1;
        bands[straight] = new Band(first, r.Start - first + 1);
    }
}
