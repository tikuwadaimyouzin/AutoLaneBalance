using System;
using System.Collections.Generic;
namespace AutoLaneBalance;

// Per-Apply provenance only. A temporary child is authorized while DataTemp
// still points to a source whose complete snapshot matched before road Apply.
// Traffic can then remove DataTemp while turning that child into permanent data.
internal sealed class RoadCommitSources<T> where T : IEquatable<T>
{
    private readonly HashSet<T> originals = new();
    private readonly HashSet<T> replacements = new();
    internal void AddOriginal(T child) => originals.Add(child);
    internal bool AuthorizeReplacement(T child, T original)
    {
        if (!originals.Contains(original)) return false;
        replacements.Add(child);
        return true;
    }
    internal bool IsOriginal(T child) => originals.Contains(child);
    internal bool Contains(T child) => originals.Contains(child) || replacements.Contains(child);
}
