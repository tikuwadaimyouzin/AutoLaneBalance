namespace AutoLaneBalance;

internal static class TrafficOverridePolicy
{
    // Selecting a vanilla node creates an EMPTY ModifiedLaneConnections buffer.
    // Remove all connections creates source entries with empty child buffers:
    // sourceCount > 0 still means an intentional override, even with zero routes.
    internal static bool HasOverrides(int sourceCount) => sourceCount != 0;
}
