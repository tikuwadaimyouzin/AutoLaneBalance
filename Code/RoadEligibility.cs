using Game.Prefabs;
using Game.Net;

namespace AutoLaneBalance;

internal static class RoadEligibility
{
    // Highway selects traffic rules; it does not make a plain one-way
    // connection layout unsuitable for Traffic's custom lane connections.
    internal static bool SupportsEdgeLane(CarLaneFlags flags) =>
        (flags & (CarLaneFlags.PublicOnly | CarLaneFlags.Twoway)) == 0;

    internal static bool SupportsNodeLane(CarLaneFlags flags) =>
        (flags & (CarLaneFlags.Roundabout | CarLaneFlags.LevelCrossing | CarLaneFlags.PublicOnly)) == 0;

    // Composition state is aggregate metadata. The actual endpoint directions
    // decide whether a road is one-way, independently of its construction order.
    internal static bool IsOneWay(int incoming, int outgoing) =>
        incoming >= 0 && outgoing >= 0 && (incoming > 0) != (outgoing > 0);
}
