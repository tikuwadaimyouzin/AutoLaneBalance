using Game.Pathfind;
using Game.Prefabs;

namespace AutoLaneBalance;

public enum LaneKind { General, Bus, Bicycle, Preserved }

public static class MixedLanePolicy
{
    public static LaneKind Classify(LaneFlags flags)
    {
        // Fixed rails, bidirectional lanes and anchored paths keep their topology.
        if ((flags & LaneFlags.Road) == 0 ||
            (flags & (LaneFlags.Track | LaneFlags.Twoway | LaneFlags.FindAnchor)) != 0) return LaneKind.Preserved;
        if ((flags & LaneFlags.BicyclesOnly) != 0) return LaneKind.Bicycle;
        if ((flags & LaneFlags.PublicOnly) != 0) return LaneKind.Bus;
        return LaneKind.General;
    }

    public static bool CanBalance(LaneKind source, LaneKind target, PathMethod methods) =>
        source == target && source != LaneKind.Preserved &&
        (methods & PathMethod.Track) == 0 &&
        (methods & (source == LaneKind.Bicycle ? PathMethod.Bicycle : PathMethod.Road)) != 0;

    public static PathMethod PermittedMethods(PathMethod methods, bool roadForbidden) =>
        roadForbidden ? methods & PathMethod.Track : methods & (PathMethod.Road | PathMethod.Bicycle | PathMethod.Track);

    public static bool MergeUnsafe(PathMethod a, bool aUnsafe, PathMethod b, bool bUnsafe)
    {
        bool aRoad = (a & (PathMethod.Road | PathMethod.Bicycle)) != 0;
        bool bRoad = (b & (PathMethod.Road | PathMethod.Bicycle)) != 0;
        if (aRoad && !bRoad) return aUnsafe;
        if (!aRoad && bRoad) return bUnsafe;
        return aUnsafe && bUnsafe;
    }

    public static PathMethod SharedMethods(PathMethod movement, PathMethod source, PathMethod target) =>
        movement & source & target & (PathMethod.Road | PathMethod.Bicycle);
}
