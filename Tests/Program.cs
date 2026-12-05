using AutoLaneBalance;

void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
int cases = 0;
for (int n = 1; n <= 16; n++)
for (int m = 1; m <= 16; m++)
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
    var sourceCounts = Enumerable.Range(0, n).Select(s => pairs.Count(p => p.Source == s)).ToArray();
    var targetCounts = Enumerable.Range(0, m).Select(t => pairs.Count(p => p.Target == t)).ToArray();
    Check(sourceCounts.Max() - sourceCounts.Min() <= 1, "balanced source fanout");
    Check(targetCounts.Max() - targetCounts.Min() <= 1, "balanced target fanin");
    Check(pairs.Select(p => (p.Source, p.Target)).SequenceEqual(LanePlan.Build(n, m).Select(p => (p.Source, p.Target))), "deterministic");
    cases++;
}
foreach (var input in new[] { (0, 1), (1, 0), (17, 1), (1, 17), (-1, 3) })
{
    bool rejected = false;
    try { LanePlan.Build(input.Item1, input.Item2); } catch (ArgumentOutOfRangeException) { rejected = true; }
    Check(rejected, "unsupported counts rejected");
}
Console.WriteLine($"PASS {cases} lane-count combinations and invalid inputs: coverage, ordering, balance, determinism.");
