using System.Collections.Generic;
using Game.Common;
using Game.Net;
using Game.Pathfind;
using Game.Prefabs;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;
using Edge = Game.Net.Edge;
using SubLane = Game.Net.SubLane;
using SecondaryLane = Game.Net.SecondaryLane;

namespace AutoLaneBalance;

public partial class BalanceSystem
{
    private bool ReadEdge(Entity node, Entity edge, out List<Endpoint> ends)
    {
        ends = new List<Endpoint>();
        if (!EntityManager.Exists(edge) || EntityManager.HasComponent<Temp>(edge) || EntityManager.HasComponent<Deleted>(edge) ||
            !EntityManager.HasComponent<Edge>(edge) || !EntityManager.HasComponent<Composition>(edge) ||
            !EntityManager.HasBuffer<SubLane>(edge)) return Reject("missing-edge-data", edge.ToString());
        var data = EntityManager.GetComponentData<Edge>(edge);
        if (data.m_Start != node && data.m_End != node) return Reject("detached-edge", edge.ToString());
        bool isEnd = data.m_End == node;
        var comp = EntityManager.GetComponentData<Composition>(edge);
        if (!EntityManager.HasBuffer<NetCompositionLane>(comp.m_Edge)) return Reject("missing-composition", edge.ToString());
        var flags = EntityManager.GetComponentData<NetCompositionData>(isEnd ? comp.m_EndNode : comp.m_StartNode).m_Flags;
        if ((flags.m_General & (CompositionFlags.General.Roundabout | CompositionFlags.General.Elevated | CompositionFlags.General.Tunnel)) != 0)
            return Reject("unsupported-structure", $"{edge}, flags={flags.m_General}");
        var forbidden = CompositionFlags.Side.ForbidLeftTurn | CompositionFlags.Side.ForbidRightTurn | CompositionFlags.Side.ForbidStraight;
        if (((flags.m_Left | flags.m_Right) & forbidden) != 0) return Reject("turn-restrictions", edge.ToString());
        var composition = EntityManager.GetBuffer<NetCompositionLane>(comp.m_Edge, true);
        int expected = 0;
        foreach (var c in composition)
        {
            if ((c.m_Flags & LaneFlags.Master) != 0) continue;
            if ((c.m_Flags & LaneFlags.Track) != 0)
            {
                if (!EntityManager.HasComponent<TrackLaneData>(c.m_Lane) ||
                    (EntityManager.GetComponentData<TrackLaneData>(c.m_Lane).m_TrackTypes & ~TrackTypes.Tram) != 0)
                    return Reject("non-tram-track", edge.ToString());
            }
            if ((c.m_Flags & LaneFlags.Road) == 0) continue;
            if ((c.m_Flags & (LaneFlags.Underground | LaneFlags.OnWater)) != 0) return Reject("unsupported-composition-lane", edge.ToString());
            if ((c.m_Flags & (LaneFlags.Twoway | LaneFlags.PublicOnly | LaneFlags.BicyclesOnly | LaneFlags.Track)) == LaneFlags.Twoway)
                return Reject("two-way-general-lane", edge.ToString());
            LaneKind kind = MixedLanePolicy.Classify(c.m_Flags);
            if (kind != LaneKind.Preserved) expected++;
        }
        var seen = new HashSet<int>();
        foreach (var sub in EntityManager.GetBuffer<SubLane>(edge, true))
        {
            Entity e = sub.m_SubLane;
            if (EntityManager.HasComponent<MasterLane>(e) || EntityManager.HasComponent<SecondaryLane>(e) ||
                !EntityManager.HasComponent<Game.Net.CarLane>(e) || !EntityManager.HasComponent<EdgeLane>(e)) continue;
            float endpoint = isEnd ? 1f : 0f;
            var delta = EntityManager.GetComponentData<EdgeLane>(e).m_EdgeDelta;
            bool incoming = delta.y == endpoint, outgoing = delta.x == endpoint;
            if (incoming == outgoing) continue;
            var lane = EntityManager.GetComponentData<Lane>(e);
            int index = (incoming ? lane.m_EndNode : lane.m_StartNode).GetLaneIndex() & 0xff;
            if (index >= composition.Length) return Reject("invalid-lane-index", edge.ToString());
            var c = composition[index];
            LaneKind kind = MixedLanePolicy.Classify(c.m_Flags);
            if (kind == LaneKind.Preserved) continue;
            if (!seen.Add(index)) return Reject("duplicate-lane-index", edge.ToString());
            if (!EntityManager.HasComponent<CarLaneData>(c.m_Lane)) return Reject("missing-car-lane-prefab", edge.ToString());
            var roadTypes = EntityManager.GetComponentData<CarLaneData>(c.m_Lane).m_RoadTypes;
            PathMethod methods = 0;
            if ((roadTypes & RoadTypes.Car) != 0) methods |= PathMethod.Road;
            if ((roadTypes & RoadTypes.Bicycle) != 0) methods |= PathMethod.Bicycle;
            var curve = EntityManager.GetComponentData<Curve>(e).m_Bezier;
            float3 position = incoming ? curve.d : curve.a;
            float3 direction = incoming ? curve.d - curve.c : curve.b - curve.a;
            if (math.lengthsq(direction.xz) < 0.0001f) return Reject("degenerate-lane", edge.ToString());
            var center = EntityManager.GetComponentData<Node>(node).m_Position;
            var right = new float2(direction.z, -direction.x);
            var local = c.m_Position; if (!isEnd) local.x = -local.x;
            ends.Add(new Endpoint { Edge = edge, Lane = index, Group = new int2(c.m_Carriageway, c.m_Group),
                LocalPosition = local, Position = position, Direction = math.normalize(direction.xz), Incoming = incoming,
                Order = math.dot(position.xz - center.xz, math.normalize(right)), Kind = kind, Methods = methods });
        }
        if (ends.Count != expected || ends.Count > LanePlan.MaxLanes) return Reject("endpoint-count-mismatch", $"{edge}, found={ends.Count}, expected={expected}");
        // A normal two-way ROAD contains distinct incoming and outgoing lanes.
        // Keep both: the planner groups each direction independently. A single
        // lane marked Twoway is a different case and remains excluded above.
        return true;
    }
}
