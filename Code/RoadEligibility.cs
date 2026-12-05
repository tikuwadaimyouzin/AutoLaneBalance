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

    internal static bool IsOneWay(CompositionState state)
    {
        // The game sets SeparatedCarriageways whenever each carriageway has a
        // single direction, including an ordinary one-way road with no median.
        bool forward = (state & CompositionState.HasForwardRoadLanes) != 0;
        bool backward = (state & CompositionState.HasBackwardRoadLanes) != 0;
        return forward != backward &&
            (state & (CompositionState.HasForwardTrackLanes | CompositionState.HasBackwardTrackLanes)) == 0;
    }
}
