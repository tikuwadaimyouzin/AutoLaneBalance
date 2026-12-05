namespace AutoLaneBalance;

internal static class RoadEligibility
{
    // Only general motor lanes determine one-way status; dedicated bike/bus
    // lanes may travel in the opposite direction without rejecting the road.
    internal static bool IsOneWay(int incoming, int outgoing) =>
        incoming >= 0 && outgoing >= 0 && (incoming > 0) != (outgoing > 0);
}
