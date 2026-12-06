using AutoLaneBalance;
using Game.Prefabs;
using Game.Net;

void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
int cases = 0;
for (int n = 1; n <= LanePlan.MaxLanes; n++)
for (int m = 1; m <= LanePlan.MaxLanes; m++)
{
    var pairs = LanePlan.Build(n, m);
    Check(pairs.Count == Math.Max(n, m), "minimal monotone coverage");
    Check(pairs.Select(p => p.Source).Distinct().Count() == n, "all incoming lanes connected");
    Check(pairs.Select(p => p.Target).Distinct().Count() == m, "all outgoing lanes reachable");
    Check(pairs.Select(p => (p.Source, p.Target)).Distinct().Count() == pairs.Count, "no duplicates");
    for (int i = 0; i < pairs.Count; i++)
    {
        Check(pairs[i].Source >= 0 && pairs[i].Source < n && pairs[i].Target >= 0 && pairs[i].Target < m, "valid indices");
        if (i > 0) Check(pairs[i - 1].Source <= pairs[i].Source && pairs[i - 1].Target <= pairs[i].Target, "no order inversion");
    }
    if (n == m) Check(pairs.All(p => p.Source == p.Target), "equal lane counts map one to one");
    var sourceCounts = new int[n];
    var targetCounts = new int[m];
    foreach (var pair in pairs) { sourceCounts[pair.Source]++; targetCounts[pair.Target]++; }
    Check(sourceCounts.Max() - sourceCounts.Min() <= 1, "balanced source fanout");
    Check(targetCounts.Max() - targetCounts.Min() <= 1, "balanced target fanin");
    Check(pairs.Select(p => (p.Source, p.Target)).SequenceEqual(LanePlan.Build(n, m).Select(p => (p.Source, p.Target))), "deterministic");
    cases++;
}
foreach (var input in new[] { (0, 1), (1, 0), (LanePlan.MaxLanes + 1, 1), (1, LanePlan.MaxLanes + 1), (-1, 3) })
{
    bool rejected = false;
    try { LanePlan.Build(input.Item1, input.Item2); } catch (ArgumentOutOfRangeException) { rejected = true; }
    Check(rejected, "unsupported counts rejected");
}
Console.WriteLine($"PASS {cases} lane-count combinations and invalid inputs: coverage, ordering, balance, determinism.");

// End-to-end planner checks for a one-way crossroads: straight + left from
// source 0, straight + right from source 1, with two shared destination roads.
MovementSpec[] Cross(int a, int b, int c, int d) => new[] {
    new MovementSpec(0, 2, a, c, 0), new MovementSpec(0, 3, a, d, Math.PI / 2),
    new MovementSpec(1, 2, b, c, -Math.PI / 2), new MovementSpec(1, 3, b, d, 0)
};
void ValidateJunction(MovementSpec[] specs)
{
    var output = JunctionPlan.Build(specs);
    Check(output.Select(p => (p.Movement, p.Source, p.Target)).Distinct().Count() == output.Count, "no duplicate connection");
    for (int i = 0; i < specs.Length; i++)
    {
        var own = output.Where(p => p.Movement == i).ToArray();
        Check(own.Length > 0, "every permitted movement retained");
        Check(own.Select(p => p.Target).Distinct().Count() == specs[i].TargetLanes,
            "EACH movement reaches EVERY lane of its destination road");
        Check(own.GroupBy(p => p.Target).All(g => g.Count(p => !p.Unsafe) == 1),
            "each movement has a primary connection into every target lane");
        for (int j = 0; j < own.Length; j++)
        {
            Check(own[j].Source >= 0 && own[j].Source < specs[i].SourceLanes && own[j].Target >= 0 && own[j].Target < specs[i].TargetLanes, "valid junction indices");
            if (j > 0) Check(own[j - 1].Source <= own[j].Source && own[j - 1].Target <= own[j].Target, "no crossing within a movement");
        }
    }
    foreach (var group in specs.GroupBy(s => s.Source))
    {
        int lanes = group.First().SourceLanes;
        var own = output.Where(p => specs[p.Movement].Source == group.Key).ToArray();
        Check(own.Select(p => p.Source).Distinct().Count() == lanes, "every input lane has an exit");
        int capacity = group.Sum(m => m.TargetLanes);
        if (capacity >= lanes)
        {
            foreach (var movement in group)
                Check(own.Where(p => specs[p.Movement].Target == movement.Target).Select(p => p.Source).Distinct().Count() <= movement.TargetLanes,
                    "direction source count, INCLUDING shared lanes, never exceeds receiving capacity");
            Check(own.All(p => !p.Unsafe), "sufficient total capacity never creates unnecessary merge paths");
        }
        else
        {
            var loads = own.GroupBy(p => (specs[p.Movement].Target,p.Target)).Select(g => g.Count()).ToArray();
            Check(loads.Max() - loads.Min() <= 1, "insufficient capacity distributes sources evenly per receiving lane");
            Check(own.Length == lanes, "overloaded approach uses only the necessary source paths, without extra sharing");
        }
        if (lanes >= group.Count())
        {
            foreach (var lane in own.GroupBy(p => p.Source))
            {
                var directions = lane.Select(p => p.Movement).Distinct().ToArray();
                if (directions.Length > 1)
                {
                    Check(directions.Length == 2, "a shared lane has exactly two permitted directions");
                    double nearest = group.Min(m => Math.Abs(m.Angle));
                    Check(directions.Any(i => Math.Abs(specs[i].Angle) == nearest), "shared direction includes the nearest-straight movement");
                }
            }
        }
    }
    foreach (var group in specs.GroupBy(s => s.Target))
    {
        int lanes = group.First().TargetLanes;
        var own = output.Where(p => specs[p.Movement].Target == group.Key).ToArray();
        Check(own.Select(p => p.Target).Distinct().Count() == lanes, "every output lane reachable");
        Check(own.GroupBy(p => p.Target).All(g => g.Select(p => p.Movement).Distinct().Count() == group.Count()),
            "every incoming movement can reach every target lane");
    }
}

int junctionCases = 0;
for (int a = 1; a <= 12; a++)
for (int b = 1; b <= 12; b++)
for (int c = 1; c <= 12; c++)
for (int d = 1; d <= 12; d++) { ValidateJunction(Cross(a, b, c, d)); junctionCases++; }
foreach (int a in new[] { 1, 7, 64, 255, 256 })
foreach (int b in new[] { 1, 6, 128, 255, 256 }) { ValidateJunction(Cross(a, b, b, a)); junctionCases++; }

var sevenSpecs = Cross(7, 7, 7, 7);
var seven = JunctionPlan.Build(sevenSpecs);
Check(seven.Count == 28 && seven.All(p => !p.Unsafe), "seven-lane cross fans out from directional source bands into every destination lane");
Check(seven.Where(p => p.Movement == 0).Select(p => p.Source).Distinct().SequenceEqual(new[] { 3, 4, 5, 6 }), "straight gets four lanes and right-side source band");
Check(seven.Where(p => p.Movement == 1).Select(p => p.Source).Distinct().SequenceEqual(new[] { 0, 1, 2 }), "one-way left turn restored to its original three lanes");
Check(seven.Where(p => p.Movement == 2).Select(p => p.Source).Distinct().SequenceEqual(new[] { 4, 5, 6 }), "one-way right turn restored to its original three lanes");

var straightSeven = seven.Where(p => p.Movement == 0).ToArray();
Check(straightSeven.Select(p => p.Target).Distinct().Count() == 7, "reported missing left three destination lanes now reachable");
Check(straightSeven.GroupBy(p => p.Source).Count(g => g.Count() == 2) == 3, "four straight lanes fan out using three 1-to-2 splits");
Console.WriteLine("7-lane straight source->target: " + string.Join(", ", straightSeven.Select(p => $"{p.Source + 1}->{p.Target + 1}")));

var sixSeven = JunctionPlan.Build(Cross(7, 6, 7, 6));
Check(sixSeven.Count == 26 && sixSeven.All(p => !p.Unsafe), "seven/six symmetric cross uses primary connections");

// Explicit lane-role patterns, left to right: left=1, straight=2, right=4.
var rolePatterns = new[] {
    new[] {7}, new[] {3,6}, new[] {3,2,6}, new[] {3,2,2,6},
    new[] {1,3,2,6,4}, new[] {1,3,2,2,6,4}, new[] {1,3,2,2,2,6,4}
};
for (int lanes = 1; lanes <= 7; lanes++)
for (int destination = 1; destination <= 7; destination++)
{
    var specs = new[] { new MovementSpec(0,1,lanes,destination,Math.PI/2),
        new MovementSpec(0,2,lanes,destination,0), new MovementSpec(0,3,lanes,destination,-Math.PI/2) };
    ValidateJunction(specs);
    var plan = JunctionPlan.Build(specs);
    var roles = Enumerable.Range(0,lanes).Select(lane => plan.Where(p => p.Source == lane)
        .Select(p => 1 << p.Movement).Distinct().Aggregate(0,(a,b) => a | b)).ToArray();
    if (destination >= lanes)
        Check(roles.SequenceEqual(rolePatterns[lanes-1]), "uncapped 1..7 lane shared straight/turn patterns remain unchanged");
    Check(!plan.Any(p => p.Unsafe && !plan.Any(q => q.Movement == p.Movement && q.Target == p.Target && !q.Unsafe)),
        "each shared lane's direction retains a primary path into every destination");
}
foreach (int lanes in new[] {8,9,10,11,12,256})
    ValidateJunction(new[] { new MovementSpec(0,1,lanes,7,Math.PI/2), new MovementSpec(0,2,lanes,7,0),
        new MovementSpec(0,3,lanes,7,-Math.PI/2) });
Console.WriteLine("PASS shared straight/turn lane patterns: all 1..7 source/destination widths, exact lane roles, full destination coverage, larger widths.");
// All 1..7 source and independent left/straight/right receiving widths.
int capacityLayouts = 0;
for (int source = 1; source <= 7; source++)
for (int left = 1; left <= 7; left++)
for (int straight = 1; straight <= 7; straight++)
for (int right = 1; right <= 7; right++)
{
    ValidateJunction(new[] { new MovementSpec(0,1,source,left,Math.PI/2),
        new MovementSpec(0,2,source,straight,0), new MovementSpec(0,3,source,right,-Math.PI/2) });
    capacityLayouts++;
}
int DirectionSources(IReadOnlyList<LaneAssignment> plan, int movement) =>
    plan.Where(p => p.Movement == movement).Select(p => p.Source).Distinct().Count();
foreach (int narrow in new[] {1,2})
{
    var spec = new[] { new MovementSpec(0,1,7,7,0), new MovementSpec(0,2,7,narrow,-Math.PI/2) };
    var plan = JunctionPlan.Build(spec);
    Check(DirectionSources(plan,1) == narrow && DirectionSources(plan,0) == 7-narrow+1,
        "reported 7->7 straight plus 1/2-lane turn caps turning sources and keeps remaining/shared sources available for straight");
    ValidateJunction(spec);
    var three = new[] { new MovementSpec(0,1,7,narrow,Math.PI/2), new MovementSpec(0,2,7,7,0),
        new MovementSpec(0,3,7,narrow,-Math.PI/2) };
    var full = JunctionPlan.Build(three);
    Check(DirectionSources(full,0) <= narrow && DirectionSources(full,2) <= narrow,
        "shared straight pattern does not expand turns beyond narrow destination capacity");
    ValidateJunction(three);
}
var overloadedEqual = JunctionPlan.Build(new[] { new MovementSpec(0,1,7,1,0), new MovementSpec(0,2,7,1,-Math.PI/2) });
Check(DirectionSources(overloadedEqual,0) == 4 && DirectionSources(overloadedEqual,1) == 3,
    "seven sources to two single-lane exits split 4/3");
var overloadedWeighted = JunctionPlan.Build(new[] { new MovementSpec(0,1,7,2,0), new MovementSpec(0,2,7,1,-Math.PI/2) });
Check(DirectionSources(overloadedWeighted,0) == 5 && DirectionSources(overloadedWeighted,1) == 2,
    "seven sources to two-lane and single-lane exits split 5/2, evenly per receiving lane");
Console.WriteLine($"PASS {capacityLayouts} receiving-capacity layouts: per-direction caps including shared lanes, reassignment, balanced overloaded merges; explicit 7->1/2 regressions.");
for (int quarter = 0; quarter < 4; quarter++)
{
    double rotate = quarter * Math.PI / 2;
    double x = Math.Cos(rotate), z = Math.Sin(rotate);
    Check(Math.Abs(JunctionPlan.TurnAngle(x, z, x, z)) < 1e-12, "rotated straight classified");
    Check(Math.Abs(JunctionPlan.TurnAngle(x, z, -z, x) - Math.PI / 2) < 1e-12, "rotated left classified");
    Check(Math.Abs(JunctionPlan.TurnAngle(x, z, z, -x) + Math.PI / 2) < 1e-12, "rotated right classified");
}
Console.WriteLine($"PASS {junctionCases} four-road layouts, one-way 7-lane 4/3 split, 7/6 layout, three-way/narrow roads, merges and rotated geometry.");

int stockCases = 0;
for (int a = 1; a <= 7; a++)
for (int b = 1; b <= 7; b++)
for (int c = 1; c <= 7; c++)
for (int d = 1; d <= 7; d++)
{
    // Four-arm junction: two adjacent sources or two opposing sources.
    ValidateJunction(Cross(a, b, c, d)); stockCases++;
    ValidateJunction(new[] {
        new MovementSpec(0, 2, a, c, Math.PI/2), new MovementSpec(0, 3, a, d, -Math.PI/2),
        new MovementSpec(1, 2, b, c, -Math.PI/2), new MovementSpec(1, 3, b, d, Math.PI/2)
    }); stockCases++;
    // Four-arm split: one source feeds left, straight and right destinations.
    ValidateJunction(new[] {
        new MovementSpec(0, 1, a, b, Math.PI/2), new MovementSpec(0, 2, a, c, 0),
        new MovementSpec(0, 3, a, d, -Math.PI/2)
    }); stockCases++;
    // Four-arm convergence: all three sources can reach the WHOLE destination.
    ValidateJunction(new[] {
        new MovementSpec(0, 3, a, d, Math.PI/2), new MovementSpec(1, 3, b, d, 0),
        new MovementSpec(2, 3, c, d, -Math.PI/2)
    }); stockCases++;
}
double[] turnAngles = { Math.PI/2, 0, -Math.PI/2 };
for (int a = 1; a <= 7; a++)
for (int b = 1; b <= 7; b++)
for (int c = 1; c <= 7; c++)
for (int missing = 0; missing < 3; missing++)
{
    var angles = turnAngles.Where((angle, i) => i != missing).ToArray();
    ValidateJunction(new[] {
        new MovementSpec(0, 1, a, b, angles[0]), new MovementSpec(0, 2, a, c, angles[1])
    }); stockCases++;
    ValidateJunction(new[] {
        new MovementSpec(0, 2, a, c, angles[0]), new MovementSpec(1, 2, b, c, angles[1])
    }); stockCases++;
}
foreach (var widths in new[] { (7,4,7,4), (7,4,4,7), (4,7,4,7), (7,7,4,4), (4,4,7,7) })
{
    var specs = Cross(widths.Item1, widths.Item2, widths.Item3, widths.Item4);
    var connections = JunctionPlan.Build(specs);
    for (int i = 0; i < specs.Length; i++)
        Check(connections.Where(p => p.Movement == i).Select(p => p.Target).Distinct().Count() == specs[i].TargetLanes,
            "7/4: no destination lane unreachable for any movement");
    // ECS iteration order and road entity ordering must not change lane roles.
    var reversed = specs.Reverse().ToArray();
    var expected = connections.Select(p => (specs[p.Movement].Source, specs[p.Movement].Target, p.Source, p.Target, p.Unsafe)).ToHashSet();
    var actual = JunctionPlan.Build(reversed).Select(p => (reversed[p.Movement].Source, reversed[p.Movement].Target, p.Source, p.Target, p.Unsafe)).ToHashSet();
    Check(expected.SetEquals(actual), "junction plan independent of movement enumeration order");
}
Check(stockCases == 11662, "all stock-width four-arm and T-junction combinations checked");
Console.WriteLine($"PASS {stockCases} stock 1..7 lane junction layouts: adjacent/opposing 2-in/2-out, 1-in/3-out, 3-in/1-out, all split/merge T orientations; explicit 7/4 regressions.");

// Each arm can be incoming-only, outgoing-only or an ordinary two-way
// road with SEPARATE incoming/outgoing lane sets. The same edge ID appears
// as source and target, but never in a newly planned U-turn to itself.
var inward = new[] { (X:0.0,Z:-1.0), (X:-1.0,Z:0.0), (X:0.0,Z:1.0), (X:1.0,Z:0.0) };
var outward = inward.Select(v => (X:-v.X,Z:-v.Z)).ToArray();
MovementSpec[] MixedCross(int[] incoming, int[] outgoing, int absent = -1)
{
    var result = new List<MovementSpec>();
    for (int source = 0; source < 4; source++)
    for (int target = 0; target < 4; target++)
    {
        if (source == target || source == absent || target == absent || incoming[source] == 0 || outgoing[target] == 0) continue;
        var a = inward[source]; var b = outward[target];
        result.Add(new MovementSpec(source,target,incoming[source],outgoing[target],
            JunctionPlan.TurnAngle(a.X,a.Z,b.X,b.Z), outgoing[source] > 0 || incoming[source] == 3));
    }
    return result.ToArray();
}
int mixedLayouts = 0;
for (int a = 1; a <= 7; a++)
for (int b = 1; b <= 7; b++)
for (int absent = -1; absent < 4; absent++)
{
    int combinations = absent == -1 ? 81 : 27;
    for (int combination = 0; combination < combinations; combination++)
    {
        var incoming = new int[4]; var outgoing = new int[4];
        int code = combination;
        for (int edge = 0; edge < 4; edge++)
        {
            if (edge == absent) continue;
            int kind = code % 3; code /= 3;
            int width = edge % 2 == 0 ? a : b;
            if (kind != 1) incoming[edge] = width;
            if (kind != 0) outgoing[edge] = width;
        }
        var specs = MixedCross(incoming,outgoing,absent);
        if (specs.Length == 0) continue;
        ValidateJunction(specs);
        // Exercise the production motor-road planner too, not just its helper.
        var publicSpecs = specs.Select(m => new PublicRoadMovement(m.Source,m.Target,m.Angle,
            Enumerable.Repeat(LaneKind.General,m.SourceLanes).ToArray(),
            Enumerable.Repeat(LaneKind.General,m.TargetLanes).ToArray(), m.ShareFractional)).ToArray();
        var actual = PublicRoadPlan.Build(publicSpecs);
        var expected = JunctionPlan.Build(specs);
        Check(actual.Select(p => (p.Movement,p.Source,p.Target,p.Unsafe)).ToHashSet().SetEquals(
            expected.Select(p => (p.Movement,p.Source,p.Target,p.Unsafe))), "same production plan for one-way and two-way roads");
        Check(actual.All(p => specs[p.Movement].Source != specs[p.Movement].Target), "no U-turn generated on a two-way edge");
        mixedLayouts++;
    }
}
// Screenshot: north->south 7-lane one-way, east/west each 3 lanes per direction.
var screenshotMixed = MixedCross(new[] {7,3,0,3},new[] {0,3,7,3});
var screenshotMixedPlan = JunctionPlan.Build(screenshotMixed);
int SourcesFor(int source, int target) => screenshotMixedPlan.Where(p =>
    screenshotMixed[p.Movement].Source == source && screenshotMixed[p.Movement].Target == target)
    .Select(p => p.Source).Distinct().Count();
Check(SourcesFor(0,2) == 5 && SourcesFor(0,1) == 2 && SourcesFor(0,3) == 2,
    "7-lane one-way has three straight-only lanes plus two shared turn/straight lanes and two exclusive turns");
Check(SourcesFor(1,3) == 2 && SourcesFor(3,1) == 2, "two-way road has two straight source lanes, not one");
foreach (int source in new[] {1,3})
{
    int target = source == 1 ? 3 : 1;
    Check(screenshotMixedPlan.Where(p => screenshotMixed[p.Movement].Source == source && screenshotMixed[p.Movement].Target == target)
        .Select(p => p.Target).Distinct().Count() == 3, "normal-road straight movement reaches all three outgoing lanes");
}
// Asymmetric per-direction counts, including reversed road orientations.
foreach (var incoming in new[] { new[]{7,1,0,3}, new[]{2,7,4,1}, new[]{1,2,3,4} })
foreach (var outgoing in new[] { new[]{0,4,6,2}, new[]{3,1,7,4}, new[]{4,3,2,1} })
    ValidateJunction(MixedCross(incoming,outgoing));
Console.WriteLine($"PASS {mixedLayouts} one-way/two-way four-arm and T-junction layouts: independent direction groups, all target lanes, no generated U-turn; screenshot 7+3/3, asymmetric widths.");

// Fractional two-direction allocation: 3/2 -> 1.5 per movement, so
// the central lane is shared. The capacity cap and overload policy still apply.
int fractionalLayouts = 0;
for (int lanes = 1; lanes <= 7; lanes++)
for (int straightWidth = 1; straightWidth <= 7; straightWidth++)
for (int turnWidth = 1; turnWidth <= 7; turnWidth++)
foreach (double angle in new[] { -Math.PI/2, Math.PI/2 })
{
    var specs = new[] { new MovementSpec(0,1,lanes,straightWidth,0,true), new MovementSpec(0,2,lanes,turnWidth,angle,true) };
    ValidateJunction(specs);
    var plan = JunctionPlan.Build(specs);
    if (lanes == 3 && straightWidth >= 2 && turnWidth >= 2)
    {
        var roles = Enumerable.Range(0,3).Select(lane => plan.Where(p => p.Source == lane)
            .Select(p => 1 << p.Movement).Distinct().Aggregate(0,(a,b) => a | b)).ToArray();
        Check(roles.SequenceEqual(angle < 0 ? new[] {1,3,2} : new[] {2,3,1}),
            "three lanes: straight / straight+right / right, or mirrored left-turn equivalent");
    }
    if (lanes % 2 == 1 && straightWidth >= (lanes+1)/2 && turnWidth >= (lanes+1)/2)
    {
        Check(DirectionSources(plan,0) == (lanes+1)/2 && DirectionSources(plan,1) == (lanes+1)/2,
            "odd source lanes round both fractional shares up using one shared lane");
        Check(plan.Where(p => p.Source == lanes/2).Select(p => p.Movement).Distinct().Count() == 2,
            "only middle lane carries both fractional movements");
    }
    fractionalLayouts++;
}
Console.WriteLine($"PASS {fractionalLayouts} two-direction fractional layouts: shared middle lane, left/right mirrors, receiving caps and balanced insufficient capacity.");

// Scope regression: in the SAME junction, the seven-lane one-way source
// stays 4/3 while the three-lane two-way source gets S / S+turn / turn.
var scopedSpecs = new[] {
    new PublicRoadMovement(0,2,0,Enumerable.Repeat(LaneKind.General,7).ToArray(),Enumerable.Repeat(LaneKind.General,3).ToArray(),false),
    new PublicRoadMovement(0,3,Math.PI/2,Enumerable.Repeat(LaneKind.General,7).ToArray(),Enumerable.Repeat(LaneKind.General,6).ToArray(),false),
    new PublicRoadMovement(1,2,-Math.PI/2,Enumerable.Repeat(LaneKind.General,3).ToArray(),Enumerable.Repeat(LaneKind.General,3).ToArray(),true),
    new PublicRoadMovement(1,3,0,Enumerable.Repeat(LaneKind.General,3).ToArray(),Enumerable.Repeat(LaneKind.General,6).ToArray(),true)
};
// Capacity limits matter: source 0's straight target is 3 lanes, so 3/4,
// exactly the pre-fractional capacity-aware allocation, with no shared lane.
var scopedPlan = PublicRoadPlan.Build(scopedSpecs);
var oneWaySource = scopedPlan.Where(p => p.Movement < 2).ToArray();
Check(DirectionSources(scopedPlan,0) == 3 && DirectionSources(scopedPlan,1) == 4,
    "one-way source retains pre-fractional capacity-aware counts");
Check(oneWaySource.GroupBy(p => p.Source).All(g => g.Select(p => p.Movement).Distinct().Count() == 1),
    "two-way fractional flag must not spread to the adjacent seven-lane one-way source");
var twoWayRoles = Enumerable.Range(0,3).Select(lane => scopedPlan.Where(p => p.Source == lane && p.Movement >= 2)
    .Select(p => p.Movement == 3 ? 1 : 2).Distinct().Aggregate(0,(a,b) => a | b)).ToArray();
Check(twoWayRoles.SequenceEqual(new[]{1,3,2}), "only two-way approach gets straight / straight+right / right");
foreach (int lanes in new[]{5,7})
{
    var oneWay = JunctionPlan.Build(new[] { new MovementSpec(0,1,lanes,7,0,false), new MovementSpec(0,2,lanes,7,-Math.PI/2,false) });
    Check(DirectionSources(oneWay,0) == (lanes+1)/2 && DirectionSources(oneWay,1) == lanes/2,
        "one-way 3/5/7 lane two-direction counts unchanged from 0.4.2");
    Check(oneWay.GroupBy(p => p.Source).All(g => g.Select(p => p.Movement).Distinct().Count() == 1),
        "no new fractional sharing for any one-way source");
}
Console.WriteLine("PASS scope isolation: adjacent one-way source unchanged, only ordinary two-way source shares fractional lane; bus/cycle presets default to no new fractional sharing.");

// Exact 7/3 one-way crossing from the log: 7-side caps left at 3;
// 3-side is S / S+right / right even though the approach itself is one-way.
var sevenThreeSpec = Cross(7,3,7,3).Select(m => new MovementSpec(m.Source,m.Target,m.SourceLanes,m.TargetLanes,m.Angle,m.SourceLanes == 3)).ToArray();
var sevenThree = JunctionPlan.Build(sevenThreeSpec);
Check(DirectionSources(sevenThree,0) == 6 && DirectionSources(sevenThree,1) == 2,
    "seven-lane approach has one exclusive left and one shared left/straight into a three-lane receiver");
var narrowRoles = Enumerable.Range(0,3).Select(lane => sevenThree.Where(p => p.Source == lane && p.Movement >= 2)
    .Select(p => p.Movement == 3 ? 1 : 2).Distinct().Aggregate(0,(a,b) => a | b)).ToArray();
Check(narrowRoles.SequenceEqual(new[]{1,3,2}), "one-way three-lane approach is S / S+right / right");
ValidateJunction(sevenThreeSpec);
Check(!ApproachDirectionPolicy.Include(CarLaneFlags.Forbidden | CarLaneFlags.TurnLeft), "forbidden turn cannot contribute an arrow");
Check(!ApproachDirectionPolicy.Include(CarLaneFlags.Unsafe | CarLaneFlags.TurnLeft), "auxiliary turn cannot contribute an arrow");
var preservedFlags = CarLaneFlags.PublicOnly | CarLaneFlags.TrafficLights | CarLaneFlags.Stop | CarLaneFlags.Highway;
Check(ApproachDirectionPolicy.Replace(preservedFlags | CarLaneFlags.TurnLeft, CarLaneFlags.Forward) == (preservedFlags | CarLaneFlags.Forward),
    "arrow correction removes stale left turn while preserving restrictions, signs and signals");
Check(ApproachDirectionPolicy.Replace(CarLaneFlags.Forward, CarLaneFlags.Forward | CarLaneFlags.TurnRight) == (CarLaneFlags.Forward | CarLaneFlags.TurnRight),
    "shared straight/right arrow reflects permitted node paths");
Console.WriteLine("PASS exact one-way 7/3 scope and approach direction flags: left uses two lanes within cap 3, three-lane S/S+R/R, no forbidden arrows or unrelated flag changes.");

// Compare the actual receiving direction, independent of whether the side
// road also has opposing traffic. Same 7->3 left turn must use the same band.
foreach (double turnAngle in new[]{Math.PI/2,-Math.PI/2})
{
    var pair = new[] { new MovementSpec(0,1,7,3,turnAngle), new MovementSpec(0,2,7,7,0) };
    var triple = pair.Concat(new[]{new MovementSpec(0,3,7,3,-turnAngle)}).ToArray();
    var pairPlan = JunctionPlan.Build(pair); var triplePlan = JunctionPlan.Build(triple);
    var twoTurn = pairPlan.Where(p => p.Movement == 0).Select(p => p.Source).ToHashSet();
    var threeTurn = triplePlan.Where(p => p.Movement == 0).Select(p => p.Source).ToHashSet();
    Check(twoTurn.SetEquals(threeTurn) && twoTurn.Count == 2,
        "one-way three-lane and two-way six-lane road have the same two turning source lanes");
    foreach (var plan in new[]{pairPlan,triplePlan})
    {
        var shared = plan.Where(p => p.Movement == 1).Select(p => p.Source).ToHashSet();
        Check(twoTurn.Count(shared.Contains) == 1, "one turn-only plus one turn/through source in both configurations");
    }
    ValidateJunction(pair); ValidateJunction(triple);
    Check(DirectionSources(pairPlan,1) == 6, "absent opposite turn is available for straight traffic");
}
Console.WriteLine("PASS comparable 7->3 receiving directions: left/right mirrors, identical two-lane turn bands with one shared lane, equal-width one-way plans retained.");

// General review: every 1..7 width pair and approach type, with road
// direction mirrors. No endpoint must be stranded; narrow turn boundary
// sharing is checked without assuming a particular 7-lane example.
int reviewedPairs = 0;
for (int source = 1; source <= 7; source++)
for (int throughWidth = 1; throughWidth <= 7; throughWidth++)
for (int turnWidth = 1; turnWidth <= 7; turnWidth++)
foreach (bool fractional in new[]{false,true})
foreach (double angle in new[]{Math.PI/2,-Math.PI/2})
{
    var specs = new[] { new MovementSpec(0,1,source,throughWidth,0,fractional),
        new MovementSpec(0,2,source,turnWidth,angle,fractional) };
    ValidateJunction(specs);
    var plan = JunctionPlan.Build(specs);
    // Every shared source must be exactly at the boundary of the two
    // contiguous directional bands, never a disconnected turn in the middle.
    var turns = plan.Where(p => p.Movement == 1).Select(p => p.Source).ToHashSet();
    var throughs = plan.Where(p => p.Movement == 0).Select(p => p.Source).ToHashSet();
    var shared = turns.Intersect(throughs).ToArray();
    Check(shared.Length <= 1, "two directions share at most one boundary lane");
    if (shared.Length == 1)
        Check(shared[0] == (angle > 0 ? turns.Max() : turns.Min()), "shared source is inner turn lane");
    reviewedPairs++;
}
// The same narrow receiving width should produce the same side-turn band
// on wide stock approaches, whether or not an opposite side exit exists.
for (int source = 5; source <= 7; source++)
for (int side = 1; side <= source/2; side++)
foreach (double angle in new[]{Math.PI/2,-Math.PI/2})
{
    var two = new[] { new MovementSpec(0,1,source,side,angle), new MovementSpec(0,2,source,source,0) };
    var three = two.Concat(new[]{new MovementSpec(0,3,source,side,-angle)}).ToArray();
    var twoPlan = JunctionPlan.Build(two); var threePlan = JunctionPlan.Build(three);
    var twoTurn = twoPlan.Where(p => p.Movement == 0).Select(p => p.Source).ToHashSet();
    var threeTurn = threePlan.Where(p => p.Movement == 0).Select(p => p.Source).ToHashSet();
    Check(twoTurn.SetEquals(threeTurn), "same narrow receiver gives identical side-turn band on 5/6/7-lane approaches");
}
// Extreme supported widths must not allow a fractional share to expand more
// than the single middle lane when receiving widths are very asymmetric.
foreach (int source in new[]{5,7,11,255})
{
    var spec = new[] { new MovementSpec(0,1,source,(source+1)/2,0,true), new MovementSpec(0,2,source,256,-Math.PI/2,true) };
    var plan = JunctionPlan.Build(spec);
    Check(DirectionSources(plan,0) == (source+1)/2 && DirectionSources(plan,1) == (source+1)/2,
        "fractional two-way plan is exactly half each, even after weighted allocation");
    ValidateJunction(spec);
}
Console.WriteLine($"PASS {reviewedPairs} reviewed two-direction layouts, 5/6/7-lane side-road comparisons and asymmetric boundary widths.");

var road = Game.Pathfind.PathMethod.Road;
var bike = Game.Pathfind.PathMethod.Bicycle;
var rail = Game.Pathfind.PathMethod.Track;
Check(MixedLanePolicy.Classify(LaneFlags.Road) == LaneKind.General, "normal road classified");
Check(MixedLanePolicy.Classify(LaneFlags.Road | LaneFlags.PublicOnly) == LaneKind.Bus, "bus-only lane classified");
Check(MixedLanePolicy.Classify(LaneFlags.Road | LaneFlags.BicyclesOnly) == LaneKind.Bicycle, "bike-only lane classified");
foreach (var flags in new[] { LaneFlags.Track, LaneFlags.Road | LaneFlags.Twoway, LaneFlags.Road | LaneFlags.FindAnchor,
    LaneFlags.Road | LaneFlags.Track | LaneFlags.Twoway, LaneFlags.Road | LaneFlags.Track | LaneFlags.FindAnchor })
    Check(MixedLanePolicy.Classify(flags) == LaneKind.Preserved, "pure rails, two-way and anchored lanes preserve topology");
Check(MixedLanePolicy.Classify(LaneFlags.Road | LaneFlags.Track) == LaneKind.General, "shared tram lane participates in general road balance");
Check(MixedLanePolicy.Classify(LaneFlags.Road | LaneFlags.Track | LaneFlags.PublicOnly) == LaneKind.Bus, "shared tram/bus road use remains bus-only");
Check(MixedLanePolicy.Classify(LaneFlags.Road | LaneFlags.Track | LaneFlags.BicyclesOnly) == LaneKind.Bicycle, "track flag does not erase bicycle restriction");
foreach (LaneKind source in Enum.GetValues<LaneKind>())
foreach (LaneKind target in Enum.GetValues<LaneKind>())
{
    if (source != target || source == LaneKind.Preserved)
        Check(!MixedLanePolicy.CanBalance(source, target, road | bike), "cross-mode transitions cannot be synthesized");
    Check(!MixedLanePolicy.CanBalance(source, target, road | rail | bike), "track methods must be preserved, never reallocated");
}
Check(MixedLanePolicy.CanBalance(LaneKind.Bus, LaneKind.Bus, road), "bus-to-bus balancing allowed");
Check(MixedLanePolicy.CanBalance(LaneKind.Bicycle, LaneKind.Bicycle, bike), "bike-to-bike balancing allowed");
Check(!MixedLanePolicy.CanBalance(LaneKind.Bicycle, LaneKind.Bicycle, road), "car method cannot enter cycle lane");
Check(!MixedLanePolicy.CanBalance(LaneKind.Bus, LaneKind.Bus, bike), "bike method cannot invent bus movements");
Check(MixedLanePolicy.SharedMethods(road | bike, road | bike, road) == road, "bike capability is not added to a car-only target");
Check(MixedLanePolicy.SharedMethods(road | bike, bike, road) == 0, "incompatible endpoints have no generated method");
Check(MixedLanePolicy.SharedMethods(road | bike, road | bike, road | bike) == (road | bike), "shared road/bike capability retained");
Check(MixedLanePolicy.PermittedMethods(road | rail, true) == rail, "road prohibition must preserve shared tram path");
Check(MixedLanePolicy.PermittedMethods(road, true) == 0, "forbidden road path not enabled");
Check(MixedLanePolicy.MergeUnsafe(road, true, rail, false), "merging tram record cannot make unsafe road connection safe");
Check(MixedLanePolicy.MergeUnsafe(rail, false, road, true), "road unsafe flag retained in either record order");
Check(!MixedLanePolicy.MergeUnsafe(road, true, road, false), "existing safe parallel road path retained");

// Regression for shared lanes: split the original connection's methods before
// planning road paths, then combine equal endpoints like the runtime adapter.
Check(MixedLanePolicy.RedistributedMethods(LaneKind.General, LaneKind.General, road | rail) == road,
    "shared car/tram connection redistributes its road use only");
Check(MixedLanePolicy.RedistributedMethods(LaneKind.Bus, LaneKind.Bus, road | rail) == road,
    "shared bus/tram connection redistributes its bus use only");
Check(MixedLanePolicy.RedistributedMethods(LaneKind.General, LaneKind.Bus, road | rail) == 0,
    "bus entry restrictions and their track paths remain unchanged");
Check(MixedLanePolicy.RedistributedMethods(LaneKind.General, LaneKind.General, rail) == 0,
    "pure track connection never invents a road movement");
int sharedLayouts = 0;
foreach (LaneKind kind in new[] { LaneKind.General, LaneKind.Bus, LaneKind.Bicycle })
for (int a = 1; a <= 7; a++)
for (int b = 1; b <= 7; b++)
foreach (bool reverseTrackSide in new[] { false, true })
{
    var specs = Cross(a,b,a,b);
    var expected = JunctionPlan.Build(specs);
    var actual = new Dictionary<(int,int,int,int), Game.Pathfind.PathMethod>();
    var fixedTracks = new HashSet<(int,int,int,int)>();
    void Add((int,int,int,int) key, Game.Pathfind.PathMethod methods)
    {
        actual.TryGetValue(key, out var old);
        actual[key] = old | methods;
    }
    var mode = kind == LaneKind.Bicycle ? bike : road;
    var roadFlags = LaneFlags.Road | (kind == LaneKind.Bus ? LaneFlags.PublicOnly :
        kind == LaneKind.Bicycle ? LaneFlags.BicyclesOnly : (LaneFlags)0);
    foreach (var movement in specs)
    {
        int trackSource = reverseTrackSide ? movement.SourceLanes - 1 : 0;
        int trackTarget = reverseTrackSide ? movement.TargetLanes - 1 : 0;
        // Every lane keeps its road class regardless of which side has rails.
        for (int lane = 0; lane < movement.SourceLanes; lane++)
            Check(MixedLanePolicy.Classify(roadFlags | (lane == trackSource ? LaneFlags.Track : (LaneFlags)0)) == kind,
                "shared lane is counted in the complete directional source band");
        for (int lane = 0; lane < movement.TargetLanes; lane++)
            Check(MixedLanePolicy.Classify(roadFlags | (lane == trackTarget ? LaneFlags.Track : (LaneFlags)0)) == kind,
                "shared lane remains a reachable destination");
        var key = (movement.Source, trackSource, movement.Target, trackTarget);
        var originalMethods = mode | rail;
        var redistributed = MixedLanePolicy.RedistributedMethods(kind, kind, originalMethods);
        Check(redistributed == mode, "road use enters the planner even on a shared node path");
        Add(key, originalMethods & ~redistributed);
        fixedTracks.Add(key);
    }
    var roadPlan = kind == LaneKind.Bicycle ? expected : PublicRoadPlan.Build(specs.Select(m =>
        new PublicRoadMovement(m.Source, m.Target, m.Angle,
            Enumerable.Range(0,m.SourceLanes).Select(i => MixedLanePolicy.Classify(roadFlags |
                (i == (reverseTrackSide ? m.SourceLanes-1 : 0) ? LaneFlags.Track : (LaneFlags)0))).ToArray(),
            Enumerable.Range(0,m.TargetLanes).Select(i => MixedLanePolicy.Classify(roadFlags |
                (i == (reverseTrackSide ? m.TargetLanes-1 : 0) ? LaneFlags.Track : (LaneFlags)0))).ToArray())).ToArray());
    Check(expected.Select(p => (p.Movement,p.Source,p.Target)).ToHashSet().IsSubsetOf(
        roadPlan.Select(p => (p.Movement,p.Source,p.Target)).ToHashSet()), "track flags do not remove any ordinary road path");
    foreach (var pair in roadPlan)
    {
        var movement = specs[pair.Movement];
        Add((movement.Source,pair.Source,movement.Target,pair.Target), mode);
    }
    var expectedRoads = roadPlan.Select(pair => (specs[pair.Movement].Source,pair.Source,specs[pair.Movement].Target,pair.Target)).ToHashSet();
    Check(actual.Where(kv => (kv.Value & mode) != 0).Select(kv => kv.Key).ToHashSet().SetEquals(expectedRoads),
        "all road paths match the full-width plan, without leftover vanilla road paths");
    Check(actual.Where(kv => (kv.Value & rail) != 0).Select(kv => kv.Key).ToHashSet().SetEquals(fixedTracks),
        "exact original track graph survives, with no track path added or removed");
    sharedLayouts++;
}
Console.WriteLine($"PASS {sharedLayouts} shared-track layouts: 1..7 widths, both track sides, car/bus/bicycle road roles, full road graph and unchanged track graph.");

int modalLayouts = 0;
foreach (var kind in new[] { LaneKind.General, LaneKind.Bus, LaneKind.Bicycle })
for (int a = 1; a <= 7; a++)
for (int b = 1; b <= 7; b++)
for (int c = 1; c <= 7; c++)
for (int d = 1; d <= 7; d++)
{
    Check(MixedLanePolicy.CanBalance(kind, kind, kind == LaneKind.Bicycle ? bike : road), "same-mode layout allowed");
    ValidateJunction(Cross(a,b,c,d));
    modalLayouts++;
}
Console.WriteLine($"PASS {modalLayouts} mode-specific 1..7 lane crossroads; bus/bike isolation, shared-road capabilities, tram/combined tram-road preservation policy, forbidden roads.");

// Bus flags must leave the ordinary full-width graph intact. Exercise the
// production planner, with bus designation on each arm and either road side.
int publicLayouts = 0;
for (int a = 1; a <= 7; a++)
for (int b = 1; b <= 7; b++)
for (int mask = 0; mask < 16; mask++)
foreach (bool rightSide in new[] { false, true })
{
    var cross = Cross(a,b,a,b);
    var widths = new Dictionary<int,int>();
    foreach (var m in cross) { widths[m.Source] = m.SourceLanes; widths[m.Target] = m.TargetLanes; }
    LaneKind[] Kinds(int edge) => Enumerable.Range(0, widths[edge])
        .Select(i => (mask & (1 << edge)) != 0 && i == (rightSide ? widths[edge]-1 : 0) ? LaneKind.Bus : LaneKind.General).ToArray();
    var specs = cross.Select(m => new PublicRoadMovement(m.Source,m.Target,m.Angle,Kinds(m.Source),Kinds(m.Target))).ToArray();
    var ordinary = JunctionPlan.Build(cross);
    var actual = PublicRoadPlan.Build(specs);
    var baseKeys = ordinary.Select(p => (p.Movement,p.Source,p.Target)).ToHashSet();
    var actualKeys = actual.Select(p => (p.Movement,p.Source,p.Target)).ToHashSet();
    Check(actualKeys.Count == actual.Count, "ordinary and bus paths coalesce without duplicates");
    Check(baseKeys.IsSubsetOf(actualKeys), "every ordinary full-width connection remains, regardless of bus flags");
    foreach (var p in ordinary.Where(p => !p.Unsafe))
        Check(actual.Any(q => q.Movement == p.Movement && q.Source == p.Source && q.Target == p.Target && !q.Unsafe),
            "bus overlay never demotes a normal primary path to auxiliary");
    foreach (var p in actual)
    {
        var m = specs[p.Movement];
        Check(p.Source >= 0 && p.Source < m.Sources.Length && p.Target >= 0 && p.Target < m.Targets.Length, "valid overlay endpoint indices");
        if (!baseKeys.Contains((p.Movement,p.Source,p.Target)))
            Check(m.Sources[p.Source] == LaneKind.Bus && m.Targets[p.Target] ==
                (m.Targets.Contains(LaneKind.Bus) ? LaneKind.Bus : LaneKind.General),
                "only necessary bus paths are added; general source assignments are untouched");
    }
    for (int i = 0; i < specs.Length; i++)
    {
        var m = specs[i];
        if (!m.Sources.Contains(LaneKind.Bus)) continue;
        var targets = Enumerable.Range(0,m.Targets.Length).Where(t => m.Targets[t] ==
            (m.Targets.Contains(LaneKind.Bus) ? LaneKind.Bus : LaneKind.General)).ToHashSet();
        var busPairs = actual.Where(p => p.Movement == i && m.Sources[p.Source] == LaneKind.Bus).ToArray();
        Check(targets.IsSubsetOf(busPairs.Select(p => p.Target).ToHashSet()), "bus straight/turn destinations reachable in every legal direction");
        Check(busPairs.Any(p => !p.Unsafe), "bus direction has a primary connection");
    }
    if (mask == 0) Check(actualKeys.SetEquals(baseKeys), "no bus flags gives precisely the ordinary graph");
    if (a == 6 && b == 6 && mask == 15)
        Check(actual.All(p => !p.Unsafe), "equal-width bus crossroad does not resurrect old auxiliary paths");
    publicLayouts++;
}
foreach (var source in new[] { new[] { LaneKind.Bus, LaneKind.Bus, LaneKind.General, LaneKind.General },
    new[] { LaneKind.Bus, LaneKind.General, LaneKind.Bus }, new[] { LaneKind.General, LaneKind.General } })
foreach (var target in new[] { new[] { LaneKind.General, LaneKind.Bus, LaneKind.Bus }, new[] { LaneKind.Bus, LaneKind.Bus },
    new[] { LaneKind.General, LaneKind.General, LaneKind.General } })
{
    var plan = PublicRoadPlan.Build(new[] { new PublicRoadMovement(0,1,0,source,target) });
    Check(Enumerable.Range(0,source.Length).All(i => plan.Any(p => p.Source == i)), "every incoming lane has an exit");
    Check(Enumerable.Range(0,target.Length).All(i => plan.Any(p => p.Target == i)), "all destination lanes reachable");
}
Console.WriteLine($"PASS {publicLayouts} bus overlays: ordinary full-width graph preserved, only bus paths added, start/end on each arm, left/right, straight/turns, multiple bus lanes and safe primary paths.");

// Reference image: a general turn lane must reach the far-right bus destination
// without crossing into the approach bus lane. Its direction comes from the
// ordinary one-way 7-lane plan (three turning, four straight).
var busApproach = new[] { LaneKind.General, LaneKind.General, LaneKind.General,
    LaneKind.General, LaneKind.General, LaneKind.General, LaneKind.Bus };
var busTurnSpecs = new[] {
    new PublicRoadMovement(0,1,0,busApproach,busApproach),
    new PublicRoadMovement(0,2,Math.PI/2,busApproach,busApproach)
};
var busTurnPlan = PublicRoadPlan.Build(busTurnSpecs);
Check(busTurnPlan.Any(p => p.Movement == 1 && p.Source == 2 && p.Target == 6 && !p.Unsafe),
    "ordinary left-turn lane reaches far-right bus destination");
Check(busTurnPlan.Any(p => p.Movement == 1 && p.Source == 2 && p.Target == 5),
    "ordinary general destination link remains");
Check(!busTurnPlan.Any(p => p.Movement == 1 && p.Source >= 3 && p.Source < 6),
    "straight-assigned general sources are never borrowed for a bus entry turn");
Check(busTurnPlan.Any(p => p.Movement == 0 && p.Source == 6 && p.Target == 6) &&
      busTurnPlan.Any(p => p.Movement == 1 && p.Source == 6 && p.Target == 6),
    "bus-specific straight/turn paths exist alongside the ordinary graph");
Console.WriteLine("PASS reference bus turn: ordinary 7-lane bands intact, general turning source reaches bus destination, bus paths added.");

var gate = new ResetRebalanceGate<int>();
Check(!gate.Observe(1, false, true, true, 0), "selecting custom junction is not a reset");
Check(!gate.Observe(1, false, false, true, 1), "preview or unrelated disappearance cannot arm reset");
Check(!gate.Observe(1, true, true, false, 2) && gate.Pending, "committed reset arms while Traffic applies it");
Check(!gate.Observe(1, false, false, true, 3), "wait one frame for vanilla lane geometry");
Check(!gate.Observe(1, false, false, true, 3), "multiple updates in same frame cannot rebalance early");
Check(gate.Observe(1, false, false, true, 4) && !gate.Pending, "completed reset rebalances without tool deselection");
Check(!gate.Observe(1, false, false, true, 5), "reset applies once");

gate.Observe(1, true, true, false, 10);
Check(!gate.Observe(1, false, true, true, 11) && !gate.Pending, "failed/cancelled reset retains manual settings");
gate.Observe(1, true, true, false, 20);
gate.Observe(1, false, false, true, 21);
Check(!gate.Observe(1, false, true, true, 22) && !gate.Pending, "fresh manual edit after reset wins");
gate.Observe(1, true, false, false, 30);
Check(gate.Observe(1, false, false, true, 31), "reset on already-vanilla junction can rebalance");
gate.Observe(1, true, true, false, 40);
Check(!gate.Observe(2, false, false, true, 41) && !gate.Pending, "changing selection cancels old target");
gate.Observe(2, true, true, false, 50);
gate.Observe(2, false, false, false, 51);
Check(!gate.Observe(2, false, false, false, 52), "editing connector blocks live reset rebalance");
Check(gate.Observe(2, false, false, true, 53), "idle selected tool finishes the pending reset");
gate.Observe(2, true, false, false, 60);
gate.Clear();
Check(!gate.Observe(2, false, false, true, 61), "disabling or leaving tool cancels pending reset");
// Empty custom buffers count as custom data (Remove all connections): preserved.
gate.Observe(2, true, true, false, 70);
Check(!gate.Observe(2, false, true, true, 71), "empty intentional custom buffer never overwritten");
Console.WriteLine("PASS reset state transitions: selected-tool completion, settled geometry, hover/no-op/cancel, manual edit, selection change, edit delay, disable, empty custom buffers.");

Check(!TrafficOverridePolicy.HasOverrides(0), "Traffic's empty selection placeholder is vanilla");
Check(TrafficOverridePolicy.HasOverrides(1), "one real source override is protected");
Check(TrafficOverridePolicy.HasOverrides(7), "Remove all: seven source overrides remain intentional even with empty child buffers");
var selectedGate = new SelectedVanillaGate<int>();
Check(!selectedGate.Observe(1, TrafficOverridePolicy.HasOverrides(0), true, false, 100), "selection waits for settled geometry");
Check(!selectedGate.Observe(1, false, true, false, 100), "same frame cannot initialize");
Check(selectedGate.Observe(1, false, true, false, 101), "untouched Traffic selection initializes without reset or deselection");
Check(!selectedGate.Observe(1, false, true, false, 102), "unsupported/no-change junction is not retried every frame");
Check(!selectedGate.Observe(2, true, true, false, 110), "existing manual override prevents initialization");
Check(!selectedGate.Observe(2, true, true, false, 111), "empty per-source overrides from Remove all are preserved");
Check(!selectedGate.Observe(3, false, false, false, 120), "manual connector editing postpones initialization");
Check(!selectedGate.Observe(3, false, true, false, 121), "idle transition starts settling");
Check(!selectedGate.Observe(3, true, true, false, 122), "new manual edit wins before initialization");
Check(!selectedGate.Observe(4, false, true, true, 130), "reset lifecycle has exclusive ownership of rebalance");
Check(!selectedGate.Observe(4, false, true, false, 131), "after reset settles before initial processing");
Check(!selectedGate.Observe(4, true, true, false, 132), "reset-generated data cannot be overwritten by initializer");
selectedGate.Observe(5, false, true, false, 140);
Check(!selectedGate.Observe(6, false, true, false, 141), "new selection cannot reuse old readiness");
Check(selectedGate.Observe(6, false, true, false, 142), "new selection initializes on its own settled frame");
selectedGate.Clear();
Check(!selectedGate.Observe(6, false, true, false, 143), "disable/load/tool change clears stale initialization state");
Console.WriteLine("PASS Traffic empty-placeholder regression: untouched selection, manual overrides, Remove all empty children, busy tool, reset integration, selection change and one-shot initialization.");

Check(RoadUpdatePolicy.CanProcessCommitted(true, false), "default tool permits committed work");
Check(RoadUpdatePolicy.CanProcessCommitted(false, true), "ROAD TOOL must not defer committed work until Traffic is opened");
Check(!RoadUpdatePolicy.CanProcessCommitted(false, false), "other editing tools remain deferred");
var roadQueue = new PendingNodeQueue<int>();
roadQueue.Mark(7, 100);
roadQueue.Mark(7, 100); roadQueue.Mark(7, 100); // node plus its adjacent edge events
Check(roadQueue.Count == 1, "duplicate dirty events coalesce");
Check(roadQueue.TryTake(100, out int newJunction) && newJunction == 7, "generation barrier, not a frame delay, makes a new junction ready");
Check(roadQueue.Count == 0, "processed event consumed once");

roadQueue.Mark(1, 200);
roadQueue.Mark(1, 201);
Check(roadQueue.TryTake(201, out _), "latest generated road is ready in its commit frame");
roadQueue.Mark(1, 210, 8);
roadQueue.Mark(1, 211);
Check(roadQueue.TryTake(211, out _), "a fresh commit supersedes a prior geometry retry delay");
roadQueue.Mark(1, 300, 10); roadQueue.Mark(2, 300, 2);
Check(roadQueue.TryTake(302, out int readyNode) && readyNode == 2, "deferred node does not starve ready junctions");
Check(!roadQueue.TryTake(302, out _), "deferred node stays queued");
Check(roadQueue.TryTake(310, out readyNode) && readyNode == 1, "deferred node eventually processed");
for (int i = 0; i < 100; i++) roadQueue.Mark(i, 400);
for (int i = 0; i < 8; i++) Check(roadQueue.TryTake(402, out _), "eight-item processing budget");
Check(roadQueue.Count == 92, "remaining work persists across frames");
roadQueue.Clear();
Check(roadQueue.Count == 0 && !roadQueue.TryTake(1000, out _), "load/disable cancels stale work");
for (int retry = 0; retry < RoadUpdatePolicy.MaxRetries; retry++)
    Check(RoadUpdatePolicy.CanRetry("incomplete-node-lanes", retry), "incomplete geometry has bounded retries");
Check(!RoadUpdatePolicy.CanRetry("incomplete-node-lanes", RoadUpdatePolicy.MaxRetries), "retry count bounded");
foreach (var reason in new[] { "missing-node", "deleted-node", "preview-node", "existing-connection-settings", "manual-lane-directions", "non-tram-track", "mixed-general-directions", "already-balanced", "turn-restrictions" })
    Check(!RoadUpdatePolicy.CanRetry(reason, 0), "protected/permanent/no-op outcomes do not spin");
var recycled = new PendingNodeQueue<(int Index, int Version)>();
recycled.Mark((1, 1), 500); recycled.Mark((1, 2), 500);
Check(recycled.Count == 2, "entity version distinguishes rebuilt node from stale entity");

// Planner + queue checks only. These do not simulate the Unity update phases.
foreach (var widths in new[] { (7,7), (7,6), (7,4) })
{
    roadQueue.Mark(1, 600);
    Check(roadQueue.TryTake(600, out _) && RoadUpdatePolicy.CanProcessCommitted(false, true), "build-event path executes with road tool still active");
    ValidateJunction(Cross(widths.Item1,widths.Item2,widths.Item1,widths.Item2));
}
Console.WriteLine("PASS road work queue and planner: immediate readiness, event coalescing, retry supersession, fairness, budgets, entity reuse and 7/7, 7/6, 7/4 plans. In-game scheduling requires a game test.");

// Same number of curves does not prove the expected lane graph was generated.
var verifySpecs = Cross(7,7,7,7);
var expectedGraph = JunctionPlan.Build(verifySpecs).ToDictionary(
    p => (verifySpecs[p.Movement].Source, p.Source, verifySpecs[p.Movement].Target, p.Target), p => road);
var oldDiagonalGraph = new Dictionary<(int,int,int,int), Game.Pathfind.PathMethod>();
foreach (var m in verifySpecs)
    for (int lane = 0; lane < 7; lane++) oldDiagonalGraph.Add((m.Source,lane,m.Target,lane), road);
Check(expectedGraph.Count == oldDiagonalGraph.Count, "reported misleading equal-count graph fixture");
Check(ConnectionCoverage.CountMissing(expectedGraph, oldDiagonalGraph) > 0, "detect wrong actual connections even with same curve count");
Check(ConnectionCoverage.CountMissing(expectedGraph, expectedGraph) == 0, "actual generated graph matches expected");
var partialGraph = new Dictionary<(int,int,int,int), Game.Pathfind.PathMethod>(expectedGraph);
partialGraph.Remove(partialGraph.Keys.First());
Check(ConnectionCoverage.CountMissing(expectedGraph, partialGraph) == 1, "single ungenerated connection detected");
var combinedExpected = new Dictionary<int, Game.Pathfind.PathMethod> { { 1, road | rail }, { 2, road | bike } };
var roadOnlyActual = new Dictionary<int, Game.Pathfind.PathMethod> { { 1, road }, { 2, road } };
Check(ConnectionCoverage.CountMissing(combinedExpected, roadOnlyActual) == 2, "road count alone cannot hide missing tram/bike paths");
var combinedActual = new Dictionary<int, Game.Pathfind.PathMethod>(combinedExpected) { { 3, road } };
Check(ConnectionCoverage.CountMissing(combinedExpected, combinedActual) == 0, "extra unrelated native paths do not cause regeneration loops");

// A single road event suffices: later main-loop frames advance the queue and
// verify its graph, without marking another road or selecting Traffic.
roadQueue.Clear();
roadQueue.Mark(1, 700);
int delivered = 0;
for (int frame = 700; frame <= 705; frame++)
    if (roadQueue.TryTake(frame, out _))
    {
        delivered++;
        Check(ConnectionCoverage.CountMissing(expectedGraph, expectedGraph) == 0, "single event has complete generated graph");
    }
Check(delivered == 1 && roadQueue.Count == 0, "no second road event needed to finish queued work");
Console.WriteLine("PASS generated-lane coverage: wrong equal-count graph, missing paths/modes, exact generation, unrelated paths and single-event completion.");

var commits = new RoadCommitGate<int>();
commits.Begin(1000, false); // preview, not Apply
commits.AuthorizeAutomatic(1, true);
Check(!commits.IsCommit(1000) && !commits.ConsumeAutomatic(1,1000,true), "preview cannot trigger road-commit retirement");
commits.Begin(1001, true);
commits.AuthorizeAutomatic(1, true);
commits.AuthorizeAutomatic(2, false); // manually edited automatic data
Check(commits.IsCommit(1001), "actual road Apply transaction captured");
Check(!commits.ConsumeAutomatic(1,1001,false), "unsuccessful apply cannot retire data");
Check(commits.ConsumeAutomatic(1,1001,true), "unchanged automatic T preset may regenerate after committed fourth arm");
Check(!commits.ConsumeAutomatic(1,1001,true), "node plus incident-edge events retire once only");
Check(!commits.ConsumeAutomatic(2,1001,true), "manual snapshot mismatch is protected");
Check(!commits.ConsumeAutomatic(3,1001,true), "unrelated manual node is protected");
commits.AuthorizeAutomatic(4,true);
Check(!commits.ConsumeAutomatic(4,1002,true), "authorization cannot leak into next frame");
commits.Begin(1002,true);
Check(!commits.ConsumeAutomatic(4,1002,true), "new transaction clears previous nodes");
commits.AuthorizeAutomatic(5,true);
commits.Clear();
Check(!commits.ConsumeAutomatic(5,1002,true), "disable/load clears pending authorizations");

// Applied event for a brand-new vanilla junction does not require ownership:
// capture its node/edge endpoints and schedule it without another road action.
commits.Begin(1100,true);
roadQueue.Clear();
Check(commits.IsCommit(1100) && !commits.ConsumeAutomatic(7,1100,true), "new node has no old automatic data to retire");
roadQueue.Mark(7,1100); roadQueue.Mark(7,1100);
Check(roadQueue.Count == 1 && roadQueue.TryTake(1102,out int appliedNode) && appliedNode == 7, "one native Applied event directly schedules junction");
ValidateJunction(Cross(7,7,7,7));
ValidateJunction(Cross(7,6,7,6));
Console.WriteLine("PASS direct road Apply trigger: preview exclusion, committed endpoints, one-shot authorization, T-to-cross rebuild, manual/unknown settings, frame boundaries and no second edit.");

// Traffic's road Apply may turn temporary children into permanent settings by
// removing DataTemp. Capture their ancestry BEFORE that component disappears.
// This models that identity transition, not Unity's actual update scheduling.
var sourceProof = new RoadCommitSources<int>();
sourceProof.AddOriginal(10); sourceProof.AddOriginal(11);
Check(sourceProof.AuthorizeReplacement(100,10), "automatic preview descendant authorized before remapping");
Check(sourceProof.AuthorizeReplacement(101,11), "second automatic descendant authorized");
Check(!sourceProof.AuthorizeReplacement(999,99), "unknown/manual source cannot authorize a replacement");
Check(!sourceProof.IsOriginal(100), "a replacement cannot act as another source root");
Check(!sourceProof.AuthorizeReplacement(102,100), "provenance cannot chain through arbitrary newly approved children");
// After Traffic deletes DataTemp, only the permanent child IDs remain.
Check(new[]{100,101}.All(sourceProof.Contains), "automatic remapped settings remain provable without DataTemp");
Check(sourceProof.Contains(10) && sourceProof.Contains(11), "in-place remaps keep original child identity");
Check(!sourceProof.Contains(999), "unknown permanent data stays protected");
Check(!new RoadCommitSources<int>().Contains(100), "authorization cannot leak to another node or Apply");
Check(!new[]{100,999}.All(sourceProof.Contains), "one unknown child protects the entire junction");

// Screenshot regression: 7-lane one-way N/S, 8-lane divided E/W = 4 each way.
var mixedSevenFour = MixedCross(new[]{7,4,0,4},new[]{0,4,7,4});
var mixedSevenFourPlan = JunctionPlan.Build(mixedSevenFour);
Check(mixedSevenFour.Length == 7 && mixedSevenFourPlan.Count == 37,
    "7-lane one-way / divided 8-lane cross has seven movements and 37 redistributed paths (native U-turns are preserved separately)");
ValidateJunction(mixedSevenFour);
Console.WriteLine("PASS road Apply provenance: temporary-to-permanent children without DataTemp, in-place remaps, unknown/manual children, no cross-node/transitive authorization; 7-lane one-way / divided 8-lane 37-path redistribution regression.");

void CheckSharedThrough(MovementSpec[] specs)
{
    var plan = JunctionPlan.Build(specs);
    foreach (var group in specs.Select((m,i)=>(Spec:m,Index:i)).GroupBy(x=>x.Spec.Source))
    {
        double nearest = group.Min(x=>Math.Abs(x.Spec.Angle));
        var throughs = group.Where(x=>Math.Abs(x.Spec.Angle)==nearest).ToArray();
        if (throughs.Length != 1) continue;
        int through = throughs[0].Index;
        var routes = plan.Where(p=>p.Movement==through).ToArray();
        var others = plan.Where(p=>p.Movement!=through && specs[p.Movement].Source==group.Key)
            .Select(p=>p.Source).ToHashSet();
        var lanes = routes.Select(p=>p.Source).Distinct().ToArray();
        var shared = lanes.Where(others.Contains).ToArray();
        var exclusive = lanes.Where(x=>!others.Contains(x)).ToArray();
        if(shared.Length==0 || exclusive.Length==0) continue;
        Check(shared.All(l=>routes.Count(p=>p.Source==l)==1), "shared through lanes have exactly one through connection when exclusive through lanes exist");
        var counts = exclusive.Select(l=>routes.Count(p=>p.Source==l)).ToArray();
        Check(counts.Max()-counts.Min()<=1,"remaining through destinations distributed evenly among through-only lanes");
        Check(routes.Select(p=>p.Target).Distinct().Count()==specs[through].TargetLanes,"every through destination still reachable");
    }
}
int sharedThroughCases=0;
for(int n=1;n<=7;n++)
for(int straight=1;straight<=7;straight++)
for(int side=1;side<=7;side++)
foreach(bool fractional in new[]{false,true})
foreach(double angle in new[]{Math.PI/2,-Math.PI/2})
{
    var two=new[]{new MovementSpec(0,1,n,straight,0,fractional),new MovementSpec(0,2,n,side,angle,fractional)};
    CheckSharedThrough(two); ValidateJunction(two); sharedThroughCases++;
    for(int opposite=1;opposite<=7;opposite++)
    {
        var three=two.Concat(new[]{new MovementSpec(0,3,n,opposite,-angle,fractional)}).ToArray();
        CheckSharedThrough(three); ValidateJunction(three); sharedThroughCases++;
    }
}
var sharedSevenSpec=new[]{new MovementSpec(0,1,7,4,Math.PI/2),new MovementSpec(0,2,7,7,0),new MovementSpec(0,3,7,4,-Math.PI/2)};
var sharedSeven=JunctionPlan.Build(sharedSevenSpec);
Check(sharedSeven.Where(p=>p.Movement==1).GroupBy(p=>p.Source).Select(g=>g.Count()).SequenceEqual(new[]{1,2,2,1,1}),
    "screenshot 7->7/4/4 through fanout becomes 1,2,2,1,1 across its five through lanes");
Check(sharedSeven.Count(p=>p.Source==1)==3 && sharedSeven.Count(p=>p.Source==2)==2,
    "highlighted shared lane loses one of four paths to the next lane on its right");
// With no through-only lane, complete target coverage takes priority over the
// preference for a single through path. Do not strand wide destination lanes.
var allShared=new[]{new MovementSpec(0,1,2,7,Math.PI/2),new MovementSpec(0,2,2,7,0),new MovementSpec(0,3,2,7,-Math.PI/2)};
ValidateJunction(allShared);
Check(JunctionPlan.Build(allShared).Count(p=>p.Movement==1)==7,"all-shared fallback retains every destination");
Console.WriteLine($"PASS {sharedThroughCases} shared-through fanout layouts: one through path on shared lanes, balanced exclusive fanout, full target coverage, mirrors, receiving caps and no-exclusive fallback; screenshot four-path overload reduced.");

// Regression: a bulldozer Apply changed automatic data before the next NetTool
// Apply could compare it to the snapshot. Both must use the SAME pre/post gate.
Check(RoadUpdatePolicy.CanCaptureCommit(false,true,true),"bulldozer Apply captures automatic provenance before deletion");
Check(RoadUpdatePolicy.CanCaptureCommit(true,false,true),"road Apply still captured");
Check(!RoadUpdatePolicy.CanCaptureCommit(false,true,false),"bulldozer hover/cancel does not authorize retirement");
Check(!RoadUpdatePolicy.CanCaptureCommit(true,false,false),"road preview does not authorize retirement");
Check(!RoadUpdatePolicy.CanCaptureCommit(false,false,true),"Traffic/manual and unknown tools cannot authorize automatic retirement");
Check(RoadUpdatePolicy.CanProcessCommitted(false,false,true),"deletion regeneration proceeds with bulldozer still active");
Check(!RoadUpdatePolicy.CanProcessCommitted(false,false,false),"other tools still deferred");
var deletionGate=new RoadCommitGate<int>();
deletionGate.Begin(2000,RoadUpdatePolicy.CanCaptureCommit(false,true,true));
deletionGate.AuthorizeAutomatic(20,true);
deletionGate.AuthorizeAutomatic(21,false); // user edited its automatic preset
Check(deletionGate.ConsumeAutomatic(20,2000,true),"unchanged automatic node retires in the deletion transaction, before later rebuild");
Check(!deletionGate.ConsumeAutomatic(21,2000,true),"manual edit remains protected during demolition");
var deletionQueue=new PendingNodeQueue<int>();
deletionQueue.Mark(20,2000);
Check(RoadUpdatePolicy.CanProcessCommitted(false,false,true) && deletionQueue.TryTake(2000,out _),
    "post-deletion node can rebalance without switching tools or opening Traffic");
deletionGate.Begin(2001,RoadUpdatePolicy.CanCaptureCommit(true,false,true));
deletionGate.AuthorizeAutomatic(20,true);
Check(deletionGate.ConsumeAutomatic(20,2001,true),"subsequent road rebuild has its own fresh authorization");
var bidirectionalFourArm=MixedCross(new[]{3,3,3,3},new[]{3,3,3,3});
Check(bidirectionalFourArm.Length==12,"four two-way roads retain all twelve non-U-turn movements");
ValidateJunction(bidirectionalFourArm);
for(int absent=0;absent<4;absent++)
{
    var afterDeletion=MixedCross(new[]{3,3,3,3},new[]{3,3,3,3},absent);
    Check(afterDeletion.Length==6,"three remaining two-way arms retain all six permitted movements");
    ValidateJunction(afterDeletion);
}
Console.WriteLine("PASS bulldozer road lifecycle: Apply vs preview/manual exclusion, immediate work, protected manual edits, independent delete/rebuild transactions and two-way 4-arm/3-arm graphs.");

int dedicatedLeftCases=0;
for(int incoming=1;incoming<=7;incoming++)
for(int throughWidth=1;throughWidth<=7;throughWidth++)
for(int leftWidth=1;leftWidth<=7;leftWidth++)
{
    bool exclusive=LaneRolePolicy.ExclusiveLeftTurn(incoming,true,true,Math.PI/2);
    Check(exclusive==(incoming>=3),"one/two incoming lanes keep sharing; three or more can dedicate left");
    var two=new[]{new MovementSpec(0,1,incoming,leftWidth,Math.PI/2,true,exclusive),new MovementSpec(0,2,incoming,throughWidth,0,true)};
    for(int rightWidth=0;rightWidth<=7;rightWidth++)
    {
        var specs=rightWidth==0 ? two : two.Concat(new[]{new MovementSpec(0,3,incoming,rightWidth,-Math.PI/2,true)}).ToArray();
        var plan=JunctionPlan.Build(specs);
        ValidateJunction(specs);
        var lefts=plan.Where(p=>p.Movement==0).Select(p=>p.Source).ToHashSet();
        var others=plan.Where(p=>p.Movement!=0).Select(p=>p.Source).ToHashSet();
        if(exclusive) Check(!lefts.Overlaps(others),"dedicated left never shares any other movement");
        else
        {
            var baseline=specs.Select(m=>new MovementSpec(m.Source,m.Target,m.SourceLanes,m.TargetLanes,m.Angle,m.ShareFractional)).ToArray();
            Check(plan.Select(p=>(p.Movement,p.Source,p.Target,p.Unsafe)).SequenceEqual(JunctionPlan.Build(baseline).Select(p=>(p.Movement,p.Source,p.Target,p.Unsafe))),
                "small one/two-lane roads exactly retain their old sharing and paths");
        }
        var publicSpecs=specs.Select(m=>new PublicRoadMovement(m.Source,m.Target,m.Angle,
            Enumerable.Repeat(LaneKind.General,m.SourceLanes).ToArray(),Enumerable.Repeat(LaneKind.General,m.TargetLanes).ToArray(),m.ShareFractional,m.ExclusiveLeft)).ToArray();
        Check(PublicRoadPlan.Build(publicSpecs).Select(p=>(p.Movement,p.Source,p.Target,p.Unsafe)).SequenceEqual(plan.Select(p=>(p.Movement,p.Source,p.Target,p.Unsafe))),
            "public-road adapter forwards dedicated-left policy");
        dedicatedLeftCases++;
    }
}
foreach(bool fromTwoWay in new[]{false,true})
foreach(bool toTwoWay in new[]{false,true})
foreach(double angle in new[]{-Math.PI/2,0,Math.PI/6,Math.PI/2})
    Check(LaneRolePolicy.ExclusiveLeftTurn(4,fromTwoWay,toTwoWay,angle)==(fromTwoWay&&toTwoWay&&angle>Math.PI/4),
        "policy is scoped to a left turn from a two-way source into a two-way destination");
var dedicatedFour=new[]{new MovementSpec(0,1,4,4,Math.PI/2,true,true),new MovementSpec(0,2,4,4,0,true),new MovementSpec(0,3,4,4,-Math.PI/2,true)};
var dedicatedFourPlan=JunctionPlan.Build(dedicatedFour);
var dedicatedFourRoles=Enumerable.Range(0,4).Select(l=>dedicatedFourPlan.Where(p=>p.Source==l).Select(p=>1<<p.Movement).Distinct().Aggregate(0,(a,b)=>a|b)).ToArray();
Check(dedicatedFourRoles.SequenceEqual(new[]{1,2,2,6}),"screenshot 4+4 two-way: left only / straight / straight / straight+right");
var dedicatedThree=new[]{new MovementSpec(0,1,3,3,Math.PI/2,true,true),new MovementSpec(0,2,3,3,0,true),new MovementSpec(0,3,3,3,-Math.PI/2,true)};
var dedicatedThreePlan=JunctionPlan.Build(dedicatedThree);
Check(Enumerable.Range(0,3).Select(l=>dedicatedThreePlan.Where(p=>p.Source==l).Select(p=>1<<p.Movement).Distinct().Aggregate(0,(a,b)=>a|b)).SequenceEqual(new[]{1,2,6}),
    "three incoming lanes: left only / straight / straight+right");
foreach(int width in new[]{1,2,3,4,5,6,7})
{
    var allTwoWay=MixedCross(new[]{width,width,width,width},new[]{width,width,width,width});
    var scoped=allTwoWay.Select(m=>new MovementSpec(m.Source,m.Target,m.SourceLanes,m.TargetLanes,m.Angle,m.ShareFractional,
        LaneRolePolicy.ExclusiveLeftTurn(m.SourceLanes,true,true,m.Angle))).ToArray();
    ValidateJunction(scoped);
    var graph=JunctionPlan.Build(scoped);
    if(width>=3) foreach(var left in scoped.Select((m,i)=>(m,i)).Where(x=>x.m.ExclusiveLeft))
    {
        var lanes=graph.Where(p=>p.Movement==left.i).Select(p=>p.Source).ToHashSet();
        Check(!graph.Any(p=>scoped[p.Movement].Source==left.m.Source&&p.Movement!=left.i&&lanes.Contains(p.Source)),
            "dedicated-left rule applies independently on all four approach orientations");
    }
}
Console.WriteLine($"PASS {dedicatedLeftCases} dedicated-left layouts: two-way scope, 1/2-lane exemptions, 3..7 widths, four rotations, full destination coverage, right sharing and motor-road adapter.");

// Explicit restore must never restart itself or accept repeated clicks.
var restore = new VanillaRestoreQueue<int>();
restore.Request(false, false);
Check(!restore.Used && !restore.Requested, "no restore request outside a city");
restore.Request(true, true);
Check(!restore.Used && !restore.Requested, "no restore request while automatic balancing is enabled");
restore.Request(true, false);
restore.Request(true, false);
Check(restore.Requested && restore.Used, "first click latches and duplicate click has no effect");
Check(restore.Begin(Enumerable.Range(0, 33)), "one snapshot accepted");
Check(!restore.Begin(new[]{999}), "duplicate start cannot replenish the snapshot");
var taken = new List<int>();
for (int frame = 0; frame < 10; frame++)
{
    int batch = Math.Min(8, restore.Count);
    for (int i = 0; i < batch; i++)
    {
        Check(restore.TryTake(out int item), "captured restore item is available");
        taken.Add(item);
        restore.Request(true, false); // repeated clicks while running
    }
}
Check(taken.SequenceEqual(Enumerable.Range(0,33)) && restore.Count == 0, "finite snapshot processed exactly once in bounded batches");
restore.Request(true,false);
Check(!restore.Requested && !restore.TryTake(out _), "completion does not unlock or restart restoration");
restore.Cancel();
restore.Request(true,false);
Check(!restore.Requested && restore.Used, "cancelling work alone does not unlock the button");
restore.Reset(); // city reloaded, automatic balancing enabled again, or game restarted
restore.Request(true,false);
Check(restore.Begin(Array.Empty<int>()) && restore.Used, "new enable cycle accepts one request even with no candidates");
restore.Request(true,false);
Check(!restore.Requested, "zero candidates still consumes the one-shot button");
restore.Reset(); restore.Request(true,false); restore.Begin(new[]{1,2,3}); restore.Reset();
Check(restore.Count==0 && !restore.Requested && !restore.Used, "re-enabling cancels remaining restoration and resets the latch");
Console.WriteLine("PASS vanilla restore: finite snapshot, bounded batches, duplicate click/start protection, empty completion, cancellation latch and city-load/enable-cycle reset.");
