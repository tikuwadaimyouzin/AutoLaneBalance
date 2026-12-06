using Game.Pathfind;
using Game.Prefabs;

namespace AutoLaneBalance;

public enum LaneKind { General, Bus, Bicycle, Preserved }

public static class MixedLanePolicy
{
    public static LaneKind Classify(LaneFlags flags)
    {
        // Classify the ROAD use of a lane. Shared tram tracks do not remove
        // its car/bus/bicycle role; Track paths are preserved separately.
        if ((flags & LaneFlags.Road) == 0 ||
            (flags & (LaneFlags.Twoway | LaneFlags.FindAnchor)) != 0) return LaneKind.Preserved;
        if ((flags & LaneFlags.BicyclesOnly) != 0) return LaneKind.Bicycle;
        if ((flags & LaneFlags.PublicOnly) != 0) return LaneKind.Bus;
        return LaneKind.General;
    }

    public static bool CanBalance(LaneKind source, LaneKind target, PathMethod methods) =>
        source == target && source != LaneKind.Preserved &&
        (methods & PathMethod.Track) == 0 &&
        (methods & (source == LaneKind.Bicycle ? PathMethod.Bicycle : PathMethod.Road)) != 0;

    // Split by transport method, not by the presence of rails on the lane.
    // Only road/bicycle methods can be redistributed; track paths remain fixed.
    public static PathMethod RedistributedMethods(LaneKind source, LaneKind target, PathMethod methods)
    {
        PathMethod roadMethods = methods & (PathMethod.Road | PathMethod.Bicycle);
        return CanBalance(source, target, roadMethods) ? roadMethods : 0;
    }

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
