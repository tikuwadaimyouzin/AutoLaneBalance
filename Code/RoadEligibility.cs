using Game.Prefabs;

namespace AutoLaneBalance;

internal static class RoadEligibility
{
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
