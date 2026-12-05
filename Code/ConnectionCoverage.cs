using System.Collections.Generic;
using Game.Pathfind;
namespace AutoLaneBalance;
internal static class ConnectionCoverage
{
    internal static int CountMissing<T>(IReadOnlyDictionary<T, PathMethod> expected, IReadOnlyDictionary<T, PathMethod> actual)
    {
        int count = 0;
        foreach (var entry in expected)
            if (!actual.TryGetValue(entry.Key, out var methods) || (methods & entry.Value) != entry.Value) count++;
        return count;
    }
}
