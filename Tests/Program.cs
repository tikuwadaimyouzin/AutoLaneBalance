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

// Regression: the game's ordinary one-way compositions carry this flag too.
foreach (var direction in new[] { CompositionState.HasForwardRoadLanes, CompositionState.HasBackwardRoadLanes })
{
    Check(RoadEligibility.IsOneWay(direction), "one-way road supported");
    Check(RoadEligibility.IsOneWay(direction | CompositionState.SeparatedCarriageways | CompositionState.Multilane),
        "ordinary multilane one-way road must not be rejected as a divided road");
    foreach (var track in new[] { CompositionState.HasForwardTrackLanes, CompositionState.HasBackwardTrackLanes })
        Check(!RoadEligibility.IsOneWay(direction | track), "track roads remain excluded");
}
Check(!RoadEligibility.IsOneWay(0), "no motor lanes excluded");
Check(!RoadEligibility.IsOneWay(CompositionState.HasForwardRoadLanes | CompositionState.HasBackwardRoadLanes |
    CompositionState.SeparatedCarriageways), "divided two-way road remains excluded");
Console.WriteLine("PASS one-way composition regression: separated flag, both directions, missing roads, tracks.");

foreach (var (n, m) in new[] { (7, 7), (7, 6), (6, 7) })
    Console.WriteLine($"Reported case {n}->{m}: " + string.Join(", ", LanePlan.Build(n, m).Select(p => $"{p.Source + 1}->{p.Target + 1}")));

// Exact edge flags from the failed in-game scan (six candidate junctions).
var observedFlags = CarLaneFlags.Highway | CarLaneFlags.LeftLimit | CarLaneFlags.ForbidPassing;
Check(RoadEligibility.SupportsEdgeLane(observedFlags), "observed Highway edge flags accepted");
Check(RoadEligibility.SupportsNodeLane(observedFlags | CarLaneFlags.Unsafe), "Highway node connections accepted");
Check(!RoadEligibility.SupportsEdgeLane(observedFlags | CarLaneFlags.PublicOnly), "public-only edge still protected");
Check(!RoadEligibility.SupportsEdgeLane(observedFlags | CarLaneFlags.Twoway), "two-way edge still excluded");
foreach (var excluded in new[] { CarLaneFlags.Roundabout, CarLaneFlags.LevelCrossing, CarLaneFlags.PublicOnly })
    Check(!RoadEligibility.SupportsNodeLane(observedFlags | excluded), "unsupported node still excluded");
foreach (var highway in new[] { (CarLaneFlags)0, CarLaneFlags.Highway })
foreach (var direction in new[] { CompositionState.HasForwardRoadLanes, CompositionState.HasBackwardRoadLanes })
{
    Check(RoadEligibility.IsOneWay(direction | CompositionState.SeparatedCarriageways) &&
        RoadEligibility.SupportsEdgeLane(highway | CarLaneFlags.LeftLimit | CarLaneFlags.ForbidPassing) &&
        RoadEligibility.SupportsNodeLane(highway | CarLaneFlags.Unsafe), "one-way combination passes eligibility");
}
Console.WriteLine("PASS observed Highway flags, normal/highway one-way eligibility for both directions; protected flags excluded.");
