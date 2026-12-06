using System;
namespace AutoLaneBalance;

internal static class LaneRolePolicy
{
    // Count actual incoming motor lanes, not the sum of both road directions.
    // Narrow approaches must retain sharing; one-way/mixed movements opt out.
    internal static bool ExclusiveLeftTurn(int incoming, bool sourceTwoWay, bool targetTwoWay, double angle) =>
        incoming >= 3 && sourceTwoWay && targetTwoWay && angle > Math.PI / 4;
}
