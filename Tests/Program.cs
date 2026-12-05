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

// Actual endpoint directions must work for either road construction direction.
for (int lanes = 1; lanes <= LanePlan.MaxLanes; lanes++)
{
    Check(RoadEligibility.IsOneWay(lanes, 0), "incoming one-way accepted");
    Check(RoadEligibility.IsOneWay(0, lanes), "outgoing one-way accepted");
    Check(!RoadEligibility.IsOneWay(lanes, 1), "mixed road excluded");
}
Check(!RoadEligibility.IsOneWay(0, 0), "empty road excluded");
Check(!RoadEligibility.IsOneWay(-1, 0), "invalid road excluded");
Console.WriteLine("PASS actual one-way endpoint directions, including reversed roads.");

// Exact edge flags from the failed in-game scan (six candidate junctions).
var observedFlags = CarLaneFlags.Highway | CarLaneFlags.LeftLimit | CarLaneFlags.ForbidPassing;
Check(RoadEligibility.SupportsEdgeLane(observedFlags), "observed Highway edge flags accepted");
Check(RoadEligibility.SupportsNodeLane(observedFlags | CarLaneFlags.Unsafe), "Highway node connections accepted");
Check(!RoadEligibility.SupportsEdgeLane(observedFlags | CarLaneFlags.PublicOnly), "public-only edge still protected");
Check(!RoadEligibility.SupportsEdgeLane(observedFlags | CarLaneFlags.Twoway), "two-way edge still excluded");
foreach (var excluded in new[] { CarLaneFlags.Roundabout, CarLaneFlags.LevelCrossing, CarLaneFlags.PublicOnly })
    Check(!RoadEligibility.SupportsNodeLane(observedFlags | excluded), "unsupported node still excluded");
Console.WriteLine("PASS observed Highway flags; protected flags excluded.");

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
        if (lanes >= group.Count())
            Check(own.GroupBy(p => p.Source).All(g => g.Select(p => p.Movement).Distinct().Count() == 1), "direction bands do not overlap when lanes suffice");
    }
    foreach (var group in specs.GroupBy(s => s.Target))
    {
        int lanes = group.First().TargetLanes;
        var own = output.Where(p => specs[p.Movement].Target == group.Key).ToArray();
        Check(own.Select(p => p.Target).Distinct().Count() == lanes, "every output lane reachable");
        Check(own.GroupBy(p => p.Target).All(g => g.Count(p => !p.Unsafe) == 1), "each target has a primary connection; only merge alternatives unsafe");
        if (lanes >= group.Count())
            Check(own.GroupBy(p => p.Target).All(g => g.Select(p => p.Movement).Distinct().Count() == 1), "different streams get separate destination bands");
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
Check(seven.Count == 14 && seven.All(p => !p.Unsafe), "seven-lane cross has 14 primary connections, not 28 unsafe connections");
Check(seven.Where(p => p.Movement == 0).Select(p => p.Source).SequenceEqual(new[] { 3, 4, 5, 6 }), "straight gets four lanes and right-side source band");
Check(seven.Where(p => p.Movement == 1).Select(p => p.Source).SequenceEqual(new[] { 0, 1, 2 }), "left turn uses left three lanes");
Check(seven.Where(p => p.Movement == 2).Select(p => p.Source).SequenceEqual(new[] { 4, 5, 6 }), "right turn uses right three lanes");
var sixSeven = JunctionPlan.Build(Cross(7, 6, 7, 6));
Check(sixSeven.Count == 13 && sixSeven.All(p => !p.Unsafe), "seven/six symmetric cross uses primary connections");

// A third direction is ordered between left and right; remainder goes straight.
foreach (int lanes in new[] { 1, 2, 3, 4, 7, 8, 256 })
{
    var specs = new[] { new MovementSpec(0, 1, lanes, 3, Math.PI / 2), new MovementSpec(0, 2, lanes, 3, 0), new MovementSpec(0, 3, lanes, 3, -Math.PI / 2) };
    ValidateJunction(specs);
    if (lanes >= 3)
    {
        var output = JunctionPlan.Build(specs);
        int straight = output.Where(p => p.Movement == 1).Select(p => p.Source).Distinct().Count();
        Check(straight == lanes / 3 + (lanes % 3 > 0 ? 1 : 0), "three-way remainder prioritizes straight");
    }
}
for (int quarter = 0; quarter < 4; quarter++)
{
    double rotate = quarter * Math.PI / 2;
    double x = Math.Cos(rotate), z = Math.Sin(rotate);
    Check(Math.Abs(JunctionPlan.TurnAngle(x, z, x, z)) < 1e-12, "rotated straight classified");
    Check(Math.Abs(JunctionPlan.TurnAngle(x, z, -z, x) - Math.PI / 2) < 1e-12, "rotated left classified");
    Check(Math.Abs(JunctionPlan.TurnAngle(x, z, z, -x) + Math.PI / 2) < 1e-12, "rotated right classified");
}
Console.WriteLine($"PASS {junctionCases} four-road layouts, 7-lane 4/3 split, 7/6 layout, three-way/narrow roads, merges and rotated geometry.");
