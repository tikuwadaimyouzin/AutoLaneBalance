using System;
using System.Collections.Generic;
using System.Linq;

namespace AutoLaneBalance;

public readonly struct MovementSpec
{
    public readonly int Source, Target, SourceLanes, TargetLanes;
    // Positive = left, zero = straight, negative = right, in radians.
    public readonly double Angle;
    public readonly bool ShareFractional;
    public MovementSpec(int source, int target, int sourceLanes, int targetLanes, double angle, bool shareFractional = false)
    { Source = source; Target = target; SourceLanes = sourceLanes; TargetLanes = targetLanes; Angle = angle; ShareFractional = shareFractional; }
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
            ShareDirections(ordered, lanes, movements, bands);
            return;
        }
        int totalTargets = group.Sum(i => movements[i].TargetLanes);
        bool overloaded = totalTargets < lanes;
        int rounds = overloaded ? lanes / totalTargets : 0;
        var counts = new int[ordered.Length];
        var limits = new int[ordered.Length];
        for (int j = 0; j < ordered.Length; j++)
        {
            int capacity = movements[ordered[j]].TargetLanes;
            // If total capacity is insufficient, each receiving lane gets the
            // same whole number of sources first, then at most one extra.
            counts[j] = overloaded ? rounds * capacity : 1;
            limits[j] = overloaded ? (rounds + 1) * capacity : capacity;
        }
        var priority = Enumerable.Range(0, ordered.Length).OrderBy(j => Math.Abs(movements[ordered[j]].Angle))
            .ThenBy(j => movements[ordered[j]].Source).ThenBy(j => movements[ordered[j]].Target).ToArray();
        int remaining = lanes - counts.Sum();
        while (remaining > 0)
        {
            if (overloaded)
            {
                foreach (int j in priority)
                    if (remaining > 0 && counts[j] < limits[j]) { counts[j]++; remaining--; }
                continue;
            }
            // Balance load per RECEIVING lane, rather than per road. A 7-lane
            // through road and 3-lane turn should not get an almost equal share.
            int best = -1;
            foreach (int j in priority)
                if (counts[j] < limits[j] && (best < 0 ||
                    counts[j] * limits[best] < counts[best] * limits[j])) best = j;
            counts[best]++; remaining--;
        }
        int start = 0;
        for (int j = 0; j < ordered.Length; j++)
        {
            bands[ordered[j]] = new Band(start, counts[j]);
            start += counts[j];
        }
        // Sharing adds paths, so do it only when the real destination capacity
        // permits it. An overloaded approach uses the minimal balanced merges.
        if (!overloaded) ShareDirections(ordered, lanes, movements, bands);
    }

    private static void ShareDirections(int[] ordered, int lanes, IReadOnlyList<MovementSpec> movements, Band[] bands)
    {
        if (ordered.Length == 2)
        {
            int half = (lanes + 1) / 2;
            if (movements[ordered[0]].ShareFractional && lanes % 2 == 1 &&
                ordered.All(i => movements[i].TargetLanes >= half))
            {
                bands[ordered[0]] = new Band(0, half);
                bands[ordered[1]] = new Band(lanes - half, half);
                return;
            }
            // Share the inner turn boundary when the turn destination is
            // narrower than through traffic. This depends on receiving width,
            // not on a hard-coded source width or one-way/two-way road type.
            int through = Math.Abs(movements[ordered[0]].Angle) < Math.Abs(movements[ordered[1]].Angle) ? ordered[0] : ordered[1];
            int turn = through == ordered[0] ? ordered[1] : ordered[0];
            var s = bands[through]; var t = bands[turn];
            int boundary = turn == ordered[0] ? t.Start + t.Count - 1 : t.Start;
            bool adjacent = turn == ordered[0] ? boundary == s.Start - 1 : boundary == s.Start + s.Count;
            if (movements[turn].TargetLanes < movements[through].TargetLanes &&
                Math.Abs(movements[through].Angle) < Math.Abs(movements[turn].Angle) &&
                adjacent && s.Count < movements[through].TargetLanes)
                bands[through] = new Band(turn == ordered[0] ? s.Start - 1 : s.Start, s.Count + 1);
            return;
        }
        if (ordered.Length != 3) return;
        int left = ordered[0], straight = ordered[1], right = ordered[2];
        if (movements[left].Angle <= 0 || movements[right].Angle >= 0 ||
            Math.Abs(movements[straight].Angle) >= Math.Abs(movements[left].Angle) ||
            Math.Abs(movements[straight].Angle) >= Math.Abs(movements[right].Angle)) return;

        int straightCapacity = movements[straight].TargetLanes;
        if (lanes <= 4 && straightCapacity >= lanes)
        {
            // Narrow approaches keep through movement available; outer lanes
            // also turn. One-lane approaches necessarily permit all directions.
            bands[left] = new Band(0, 1);
            bands[straight] = new Band(0, lanes);
            bands[right] = new Band(lanes - 1, 1);
            return;
        }
        var original = bands[straight];
        var l = bands[left]; var r = bands[right];
        if (lanes >= 5)
        {
            if (l.Count == 1 && movements[left].TargetLanes >= 2) l = new Band(l.Start, 2);
            if (r.Count == 1 && movements[right].TargetLanes >= 2) r = new Band(r.Start - 1, 2);
        }
        bands[left] = l; bands[right] = r;
        int availableLeft = original.Start - (l.Start + l.Count - 1);
        int availableRight = r.Start - (original.Start + original.Count - 1);
        int extra = Math.Min(straightCapacity - original.Count, availableLeft + availableRight);
        int addLeft = Math.Min(availableLeft, (extra + 1) / 2);
        int addRight = Math.Min(availableRight, extra - addLeft);
        addLeft += Math.Min(availableLeft - addLeft, extra - addLeft - addRight);
        bands[straight] = new Band(original.Start - addLeft, original.Count + addLeft + addRight);
    }
}
