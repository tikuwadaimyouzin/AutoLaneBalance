using System.Diagnostics;
using System.Text.Json;
using AutoLaneBalance;

var ordinary = new List<MovementSpec[]>();
var publicRoads = new List<PublicRoadMovement[]>();
for (int n=1;n<=7;n++)
for (int a=1;a<=7;a++)
for (int b=1;b<=7;b++)
{
    foreach (bool fractional in new[]{false,true})
    foreach (double angle in new[]{Math.PI/2,-Math.PI/2})
        ordinary.Add(new[]{new MovementSpec(0,1,n,a,0,fractional),new MovementSpec(0,2,n,b,angle,fractional)});
    for (int c=1;c<=7;c++)
        ordinary.Add(new[]{new MovementSpec(0,1,n,a,Math.PI/2),new MovementSpec(0,2,n,b,0),new MovementSpec(0,3,n,c,-Math.PI/2)});
}
for (int a=1;a<=7;a++)
for (int b=1;b<=7;b++)
for (int mask=0;mask<16;mask++)
{
    LaneKind[] Lanes(int edge,int count) => Enumerable.Range(0,count).Select(i =>
        (mask&(1<<edge))!=0 && i==count-1 ? LaneKind.Bus : LaneKind.General).ToArray();
    publicRoads.Add(new[]{
        new PublicRoadMovement(0,2,0,Lanes(0,a),Lanes(2,a),a==3),
        new PublicRoadMovement(0,3,Math.PI/2,Lanes(0,a),Lanes(3,b),a==3),
        new PublicRoadMovement(1,2,-Math.PI/2,Lanes(1,b),Lanes(2,a),b==3),
        new PublicRoadMovement(1,3,0,Lanes(1,b),Lanes(3,b),b==3)});
}
// Hash ordered results, including movement identity and Unsafe. Refactoring
// must preserve ordering too, not merely the number of generated paths.
ulong fingerprint=14695981039346656037UL;
void Mix(int value) { unchecked { fingerprint=(fingerprint^(uint)value)*1099511628211UL; } }
void Hash(List<LaneAssignment> plan)
{
    Mix(plan.Count);
    foreach (var p in plan) { Mix(p.Movement); Mix(p.Source); Mix(p.Target); Mix(p.Unsafe?1:0); }
}
foreach(var spec in ordinary) Hash(JunctionPlan.Build(spec));
foreach(var spec in publicRoads) Hash(PublicRoadPlan.Build(spec));
string hash=fingerprint.ToString("X16");
int expectIndex=Array.IndexOf(args,"--expect");
string expected=expectIndex>=0 ? args.ElementAtOrDefault(expectIndex+1) : "8F4976B42B2BCF55";
if(!string.Equals(expected,hash,StringComparison.OrdinalIgnoreCase))
    throw new Exception($"Allocation output changed: expected {expected}, actual {hash}");
if(args.Contains("--verify-only"))
{
    Console.WriteLine(JsonSerializer.Serialize(new { cases=ordinary.Count+publicRoads.Count, fingerprint=hash, verified=true }));
    return;
}
long Run()
{
    long paths=0;
    foreach(var spec in ordinary) paths+=JunctionPlan.Build(spec).Count;
    foreach(var spec in publicRoads) paths+=PublicRoadPlan.Build(spec).Count;
    return paths;
}
for(int i=0;i<3;i++) Run();
const int repetitions=5, samples=5;
var timings=new double[samples]; var allocations=new long[samples]; long checksum=0;
for(int sample=0;sample<samples;sample++)
{
    GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
    long before=GC.GetAllocatedBytesForCurrentThread();
    var watch=Stopwatch.StartNew();
    for(int i=0;i<repetitions;i++) checksum+=Run();
    watch.Stop();
    allocations[sample]=GC.GetAllocatedBytesForCurrentThread()-before;
    timings[sample]=watch.Elapsed.TotalMilliseconds;
}
Array.Sort(timings); Array.Sort(allocations);
int cases=ordinary.Count+publicRoads.Count;
Console.WriteLine(JsonSerializer.Serialize(new {
    runtime=System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
    cases, fingerprint=hash, samples, repetitions,
    medianMilliseconds=timings[samples/2],
    bytesPerPlan=allocations[samples/2]/(double)(cases*repetitions), checksum
}));
