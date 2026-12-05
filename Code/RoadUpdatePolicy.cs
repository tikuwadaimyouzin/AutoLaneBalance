namespace AutoLaneBalance;

internal static class RoadUpdatePolicy
{
    internal const int SettleFrames = 2;
    internal const int MaxRetries = 3;
    internal static bool CanProcessCommitted(bool defaultTool, bool roadTool) => defaultTool || roadTool;
    internal static bool CanRetry(string reason, int attempts) => attempts < MaxRetries &&
        (reason == "missing-node-buffers" || reason == "missing-edge-data" || reason == "missing-composition" ||
         reason == "endpoint-count-mismatch" || reason == "missing-node-lane" || reason == "unmatched-node-lane" ||
         reason == "degenerate-lane" || reason == "invalid-lane-index" || reason == "incomplete-node-lanes");
}
