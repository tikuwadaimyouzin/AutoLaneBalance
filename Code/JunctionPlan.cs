using System;
using System.Collections.Generic;

namespace AutoLaneBalance;

public readonly struct MovementSpec
{
    public readonly int Source, Target, SourceLanes, TargetLanes;
    // Positive = left, zero = straight, negative = right, in radians.
    public readonly double Angle;
    public readonly bool ShareFractional, ExclusiveLeft;
    public MovementSpec(int source, int target, int sourceLanes, int targetLanes, double angle, bool shareFractional = false, bool exclusiveLeft = false)
    { Source = source; Target = target; SourceLanes = sourceLanes; TargetLanes = targetLanes; Angle = angle; ShareFractional = shareFractional; ExclusiveLeft = exclusiveLeft; }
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
        int count = movements.Count;
        var ids = new int[count];
        for (int i = 0; i < count; i++)
        {
            ids[i] = i;
            var m = movements[i];
            if (m.SourceLanes < 1 || m.TargetLanes < 1 || m.SourceLanes > LanePlan.MaxLanes || m.TargetLanes > LanePlan.MaxLanes ||
                double.IsNaN(m.Angle) || double.IsInfinity(m.Angle) || Math.Abs(m.Angle) > Math.PI)
                throw new ArgumentException("Invalid movement.", nameof(movements));
            // Supported junctions have at most twelve movements. Comparing
            // this short list avoids hash maps and grouping iterator objects.
            for (int j = 0; j < i; j++)
            {
                var other = movements[j];
                if (m.Source == other.Source)
                {
                    if (m.Target == other.Target) throw new ArgumentException("Duplicate movement.", nameof(movements));
                    if (m.SourceLanes != other.SourceLanes) throw new ArgumentException("Inconsistent source lane count.");
                }
                if (m.Target == other.Target && m.TargetLanes != other.TargetLanes)
                    throw new ArgumentException("Inconsistent target lane count.");
            }
        }
        var sourceBands = new Band[count];
        for (int i = 0; i < count; i++)
        {
            int source = movements[i].Source;
            bool processed = false;
            for (int j = 0; j < i; j++)
                if (movements[j].Source == source) { processed = true; break; }
            if (processed) continue;
            int size = 0;
            for (int j = i; j < count; j++) if (movements[j].Source == source) size++;
            var group = new int[size];
            for (int j = i, index = 0; j < count; j++) if (movements[j].Source == source) group[index++] = j;
            Allocate(group, movements[i].SourceLanes, movements, sourceBands);
            KeepLeftExclusive(group, movements, sourceBands);
        }
        Sort(ids, (a, b) => ComparePriority(movements[a], movements[b]));
        int capacity = 0;
        for (int i = 0; i < count; i++) capacity += Math.Max(sourceBands[i].Count, movements[i].TargetLanes);
        var result = new List<LaneAssignment>(capacity);
        foreach (int i in ids)
        {
            var band = sourceBands[i];
            int targets = movements[i].TargetLanes;
            var throughCounts = SharedThroughCounts(i, movements, sourceBands);
            if (throughCounts != null)
            {
                int target = 0;
                for (int source = 0; source < throughCounts.Length; source++)
                    for (int j = 0; j < throughCounts[source]; j++)
                        result.Add(new LaneAssignment(i, band.Start + source, target++, false));
                continue;
            }
            int pairs = Math.Max(band.Count, targets), previousTarget = -1;
            for (int j = 0; j < pairs; j++)
            {
                var pair = LanePlan.PairAt(j, band.Count, targets, pairs);
                result.Add(new LaneAssignment(i, band.Start + pair.Source, pair.Target, pair.Target == previousTarget));
                previousTarget = pair.Target;
            }
        }
        return result;
    }

    // Keep a shared turn/through lane's THROUGH fanout at one whenever a
    // through-only lane can cover the remaining destinations. Direction bands,
    // turn mappings and standalone LanePlan behavior are unchanged.
    private static int[] SharedThroughCounts(int index, IReadOnlyList<MovementSpec> movements, Band[] bands)
    {
        var movement = movements[index];
        var band = bands[index];
        if (movement.TargetLanes <= band.Count) return null;
        for (int i = 0; i < movements.Count; i++)
            if (i != index && movements[i].Source == movement.Source &&
                Math.Abs(movements[i].Angle) <= Math.Abs(movement.Angle)) return null;

        int[] counts = null;
        int shared = 0;
        for (int i = 0; i < movements.Count; i++)
        {
            if (i == index || movements[i].Source != movement.Source) continue;
            int start = Math.Max(band.Start, bands[i].Start);
            int end = Math.Min(band.Start + band.Count, bands[i].Start + bands[i].Count);
            if (start >= end) continue;
            counts ??= new int[band.Count];
            for (int lane = start; lane < end; lane++)
                if (counts[lane - band.Start] == 0) { counts[lane - band.Start] = -1; shared++; }
        }
        if (counts == null || shared == band.Count) return null;
        int exclusive = band.Count - shared, remaining = movement.TargetLanes - shared;
        int ordinal = 0;
        for (int lane = 0; lane < counts.Length; lane++)
        {
            if (counts[lane] < 0) { counts[lane] = 1; continue; }
            // Same monotone, balanced partition as LanePlan, applied only to
            // through-only lanes after reserving one target per shared lane.
            int first = (ordinal * remaining + exclusive - 1) / exclusive;
            int next = ((ordinal + 1) * remaining + exclusive - 1) / exclusive;
            counts[lane] = next - first;
            ordinal++;
        }
        return counts;
    }

    private static void KeepLeftExclusive(int[] group, IReadOnlyList<MovementSpec> movements, Band[] bands)
    {
        foreach (int left in group)
        {
            var movement = movements[left];
            if (!movement.ExclusiveLeft || movement.SourceLanes < 3 || movement.Angle <= 0) continue;
            int boundary = bands[left].Start + bands[left].Count;
            foreach (int other in group)
            {
                if (other == left) continue;
                var band = bands[other];
                if (band.Start >= boundary) continue;
                // Remove the shared left boundary from through traffic. If a
                // very narrow receiving band was wholly shared, its one path
                // moves to the first lane immediately to the right instead.
                if (boundary < movement.SourceLanes)
                    bands[other] = new Band(boundary, Math.Max(1, band.Start + band.Count - boundary));
            }
            return;
        }
    }

    private static int ComparePriority(MovementSpec a, MovementSpec b)
    {
        int value = Math.Abs(a.Angle).CompareTo(Math.Abs(b.Angle));
        if (value == 0) value = a.Source.CompareTo(b.Source);
        if (value == 0) value = a.Target.CompareTo(b.Target);
        return value;
    }

    // Stable insertion sort is sufficient for these tiny groups, and preserves
    // the original LINQ tie order without allocating sorted enumerables.
    private static void Sort(int[] values, Comparison<int> compare)
    {
        for (int i = 1; i < values.Length; i++)
        {
            int value = values[i], j = i - 1;
            while (j >= 0 && compare(value, values[j]) < 0) { values[j + 1] = values[j]; j--; }
            values[j + 1] = value;
        }
    }

    private static void Allocate(int[] group, int lanes, IReadOnlyList<MovementSpec> movements, Band[] bands)
    {
        // Both road sides are ordered left-to-right in their driving direction.
        var ordered = group;
        Sort(ordered, (a, b) => {
            int value = movements[b].Angle.CompareTo(movements[a].Angle);
            if (value == 0) value = movements[a].Source.CompareTo(movements[b].Source);
            if (value == 0) value = movements[a].Target.CompareTo(movements[b].Target);
            return value;
        });
        if (lanes < group.Length)
        {
            // Narrow roads must share a lane to preserve every allowed movement.
            for (int j = 0; j < ordered.Length; j++) bands[ordered[j]] = new Band(j * lanes / ordered.Length, 1);
            ShareDirections(ordered, lanes, movements, bands);
            return;
        }
        int totalTargets = 0;
        foreach (int i in group) totalTargets += movements[i].TargetLanes;
        bool overloaded = totalTargets < lanes;
        int rounds = overloaded ? lanes / totalTargets : 0;
        var counts = new int[ordered.Length];
        var limits = new int[ordered.Length];
        int allocated = 0;
        for (int j = 0; j < ordered.Length; j++)
        {
            int capacity = movements[ordered[j]].TargetLanes;
            // If total capacity is insufficient, each receiving lane gets the
            // same whole number of sources first, then at most one extra.
            counts[j] = overloaded ? rounds * capacity : 1;
            limits[j] = overloaded ? (rounds + 1) * capacity : capacity;
            allocated += counts[j];
        }
        var priority = new int[ordered.Length];
        for (int j = 0; j < priority.Length; j++) priority[j] = j;
        Sort(priority, (a, b) => ComparePriority(movements[ordered[a]], movements[ordered[b]]));
        int remaining = lanes - allocated;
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
            // Keep the ordinary integer allocation (remainder favors through)
            // when this left turn must be dedicated, instead of rounding both
            // directions up into an overlapping fractional band.
            if (lanes >= 3 && movements[ordered[0]].ExclusiveLeft) return;
            int half = (lanes + 1) / 2;
            if (movements[ordered[0]].ShareFractional && lanes % 2 == 1 &&
                movements[ordered[0]].TargetLanes >= half && movements[ordered[1]].TargetLanes >= half)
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
