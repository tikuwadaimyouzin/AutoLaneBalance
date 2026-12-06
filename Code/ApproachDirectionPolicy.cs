using Game.Net;

namespace AutoLaneBalance;

internal static class ApproachDirectionPolicy
{
    internal const CarLaneFlags Mask = CarLaneFlags.Forward | CarLaneFlags.TurnLeft | CarLaneFlags.TurnRight |
        CarLaneFlags.GentleTurnLeft | CarLaneFlags.GentleTurnRight;
    internal static bool Include(CarLaneFlags flags) => (flags & (CarLaneFlags.Forbidden | CarLaneFlags.Unsafe)) == 0;
    internal static CarLaneFlags Replace(CarLaneFlags current, CarLaneFlags actual) => (current & ~Mask) | (actual & Mask);
}
