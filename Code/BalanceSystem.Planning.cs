using System;
using System.Collections.Generic;
using System.Linq;
using Game.Net;
using Game.Pathfind;
using Game.Prefabs;
using Traffic.Components.LaneConnections;
using Unity.Entities;
using Unity.Mathematics;
using Edge = Game.Net.Edge;
using SubLane = Game.Net.SubLane;

namespace AutoLaneBalance;

public partial class BalanceSystem
{
    private sealed class Endpoint
    {
        internal Entity Edge;
        internal int Lane;
        internal int2 Group;
        internal float3 LocalPosition, Position;
        internal float2 Direction;
        internal float Order;
        internal bool Incoming;
        internal LaneKind Kind;
        internal PathMethod Methods;
    }
    private sealed class Movement
    {
        internal Entity Source, Target;
        internal LaneKind Kind;
        internal PathMethod Methods;
    }

    private Endpoint StoredEndpoint(Entity node, Entity edge, int index, bool incoming,
        Dictionary<(Entity, int, bool), Endpoint> endpoints)
    {
        var key = (edge, index, incoming);
        if (endpoints.TryGetValue(key, out var value)) return value;
        var comp = EntityManager.GetComponentData<Composition>(edge);
        var lanes = EntityManager.GetBuffer<NetCompositionLane>(comp.m_Edge, true);
        if (index < 0 || index >= lanes.Length) throw new InvalidOperationException("Invalid preserved lane index.");
        var lane = lanes[index];
        var position = lane.m_Position;
        if (EntityManager.GetComponentData<Edge>(edge).m_End != node) position.x = -position.x;
        value = new Endpoint { Edge = edge, Lane = index, Group = new int2(lane.m_Carriageway, lane.m_Group),
            LocalPosition = position, Incoming = incoming, Kind = LaneKind.Preserved };
        endpoints.Add(key, value);
        return value;
    }

    private static void AddConnection(Dictionary<Endpoint, List<GeneratedConnection>> plan, Endpoint source, GeneratedConnection connection)
    {
        if (!plan.TryGetValue(source, out var list)) plan.Add(source, list = new List<GeneratedConnection>());
        for (int i = 0; i < list.Count; i++)
        {
            var old = list[i];
            if (old.targetEntity != connection.targetEntity || old.laneIndexMap.y != connection.laneIndexMap.y) continue;
            // A shared tram/road pair must be one combined record. Traffic keys
            // connections by endpoints; separate Road and Track entries can lose rails.
            old.isUnsafe = MixedLanePolicy.MergeUnsafe(old.method, old.isUnsafe, connection.method, connection.isUnsafe);
            old.method |= connection.method;
            list[i] = old;
            return;
        }
        list.Add(connection);
    }

    private static HashSet<(Entity, int, Entity, int, PathMethod, bool)> ConnectionSet(Dictionary<Endpoint, List<GeneratedConnection>> plan)
    {
        var result = new HashSet<(Entity, int, Entity, int, PathMethod, bool)>();
        foreach (var list in plan.Values) foreach (var item in list)
            result.Add((item.sourceEntity, item.laneIndexMap.x, item.targetEntity, item.laneIndexMap.y, item.method, item.isUnsafe));
        return result;
    }

    private bool TryBalance(Entity node)
    {
        string protection = ProtectionReason(node);
        if (protection != null) return Reject(protection, node.ToString());
        if (!EntityManager.HasBuffer<ConnectedEdge>(node) || !EntityManager.HasBuffer<SubLane>(node)) return Reject("missing-node-buffers", node.ToString());
        var attached = EntityManager.GetBuffer<ConnectedEdge>(node, true);
        if (attached.Length < 3 || attached.Length > 4) return Reject("not-3-or-4-arm", $"{node}, edges={attached.Length}");
        var edges = new List<Entity>();
        var endpoints = new Dictionary<(Entity, int, bool), Endpoint>();
        foreach (var edge in attached)
        {
            if (edges.Contains(edge.m_Edge)) return Reject("duplicate-edge", node.ToString());
            if (!ReadEdge(node, edge.m_Edge, out var ends)) return false;
            edges.Add(edge.m_Edge);
            foreach (var end in ends) endpoints.Add((end.Edge, end.Lane, end.Incoming), end);
        }

        var movements = new Dictionary<(LaneKind, Entity, Entity), Movement>();
        var motorMovements = new Dictionary<(Entity, Entity), PathMethod>();
        var preserved = new List<GeneratedConnection>();
        var originalPlan = new Dictionary<Endpoint, List<GeneratedConnection>>();
        var plan = new Dictionary<Endpoint, List<GeneratedConnection>>();
        foreach (var entry in EntityManager.GetBuffer<SubLane>(node, true))
        {
            Entity e = entry.m_SubLane;
            if (EntityManager.HasComponent<MasterLane>(e)) continue;
            PathMethod methods = entry.m_PathMethods & (PathMethod.Road | PathMethod.Bicycle | PathMethod.Track);
            if (methods == 0) continue;
            bool unsafeConnection = false;
            if (EntityManager.HasComponent<Game.Net.CarLane>(e))
            {
                var car = EntityManager.GetComponentData<Game.Net.CarLane>(e);
                if ((car.m_Flags & CarLaneFlags.Forbidden) != 0)
                {
                    // Road prohibitions must not erase a permitted tram path.
                    methods = MixedLanePolicy.PermittedMethods(methods, true);
                    if (methods == 0) continue;
                }
                if ((car.m_Flags & CarLaneFlags.Roundabout) != 0) return Reject("roundabout-node", node.ToString());
                unsafeConnection = (car.m_Flags & CarLaneFlags.Unsafe) != 0;
            }
            if (!EntityManager.HasComponent<Lane>(e)) return Reject("missing-node-lane", e.ToString());
            var lane = EntityManager.GetComponentData<Lane>(e);
            Entity sourceEdge = Traffic.Systems.Helpers.NetUtils.FindEdge(attached, lane.m_StartNode);
            Entity targetEdge = Traffic.Systems.Helpers.NetUtils.FindEdge(attached, lane.m_EndNode);
            if (sourceEdge == Entity.Null || targetEdge == Entity.Null) return Reject("unmatched-node-lane", $"{node}, lane={e}");
            var source = StoredEndpoint(node, sourceEdge, lane.m_StartNode.GetLaneIndex() & 0xff, true, endpoints);
            var target = StoredEndpoint(node, targetEdge, lane.m_EndNode.GetLaneIndex() & 0xff, false, endpoints);
            var original = new GeneratedConnection {
                sourceEntity = sourceEdge, targetEntity = targetEdge, laneIndexMap = new int2(source.Lane, target.Lane),
                carriagewayAndGroupIndexMap = new int4(source.Group, target.Group), lanePositionMap = new float3x2(source.LocalPosition, target.LocalPosition),
                method = methods, isUnsafe = unsafeConnection
            };
            AddConnection(originalPlan, source, original);
            bool motorRoad = sourceEdge != targetEdge && PublicRoadPlan.IsMotorRoad(source.Kind) &&
                PublicRoadPlan.IsMotorRoad(target.Kind) && (methods & PathMethod.Road) != 0;
            PathMethod redistributed = sourceEdge == targetEdge ? 0 : motorRoad ?
                methods & (PathMethod.Road | PathMethod.Bicycle) :
                MixedLanePolicy.RedistributedMethods(source.Kind, target.Kind, methods);
            PathMethod fixedMethods = methods & ~redistributed;
            if (fixedMethods != 0)
            {
                // A shared Road|Track connection contains two independent uses.
                // Keep only its fixed methods here; redistribute its road use
                // along with the other lanes, then merge equal endpoints below.
                var fixedConnection = original;
                fixedConnection.method = fixedMethods;
                AddConnection(plan, source, fixedConnection);
                preserved.Add(fixedConnection);
            }
            if (redistributed == 0) continue;
            if (motorRoad)
            {
                var motorKey = (sourceEdge, targetEdge);
                motorMovements.TryGetValue(motorKey, out var existing);
                motorMovements[motorKey] = existing | redistributed;
                continue;
            }
            var key = (source.Kind, sourceEdge, targetEdge);
            if (!movements.TryGetValue(key, out var movement))
                movements.Add(key, movement = new Movement { Source = sourceEdge, Target = targetEdge, Kind = source.Kind });
            movement.Methods |= redistributed;
        }

        var motorSources = endpoints.Values.Where(x => x.Incoming && PublicRoadPlan.IsMotorRoad(x.Kind))
            .GroupBy(x => x.Edge).ToDictionary(g => g.Key, g => g.OrderBy(x => x.Order).ThenBy(x => x.Lane).ToList());
        var motorTargets = endpoints.Values.Where(x => !x.Incoming && PublicRoadPlan.IsMotorRoad(x.Kind))
            .GroupBy(x => x.Edge).ToDictionary(g => g.Key, g => g.OrderBy(x => x.Order).ThenBy(x => x.Lane).ToList());
        var motorKeys = motorMovements.Keys.OrderBy(k => k.Item1).ThenBy(k => k.Item2).ToArray();
        var motorSpecs = new List<PublicRoadMovement>();
        foreach (var key in motorKeys)
        {
            var from = motorSources[key.Item1]; var to = motorTargets[key.Item2];
            float2 incoming = float2.zero, outgoing = float2.zero;
            foreach (var lane in from) incoming += lane.Direction;
            foreach (var lane in to) outgoing += lane.Direction;
            double angle = JunctionPlan.TurnAngle(incoming.x, incoming.y, outgoing.x, outgoing.y);
            bool sourceTwoWay = from.Any(x => x.Kind == LaneKind.General) &&
                motorTargets.TryGetValue(key.Item1, out var opposite) && opposite.Any(x => x.Kind == LaneKind.General);
            bool targetTwoWay = to.Any(x => x.Kind == LaneKind.General) &&
                motorSources.TryGetValue(key.Item2, out var reverse) && reverse.Any(x => x.Kind == LaneKind.General);
            motorSpecs.Add(new PublicRoadMovement(edges.IndexOf(key.Item1), edges.IndexOf(key.Item2), angle,
                from.Select(x => x.Kind).ToArray(), to.Select(x => x.Kind).ToArray(),
                from.Count == 3 || sourceTwoWay, LaneRolePolicy.ExclusiveLeftTurn(from.Count, sourceTwoWay, targetTwoWay, angle)));
        }
        var motorPlan = PublicRoadPlan.Build(motorSpecs);
        foreach (var pair in motorPlan)
        {
            var key = motorKeys[pair.Movement];
            var a = motorSources[key.Item1][pair.Source]; var b = motorTargets[key.Item2][pair.Target];
            PathMethod method = MixedLanePolicy.SharedMethods(motorMovements[key], a.Methods, b.Methods);
            if ((method & PathMethod.Road) == 0) return Reject("incompatible-mode-gap", node.ToString());
            AddConnection(plan, a, new GeneratedConnection {
                sourceEntity = a.Edge, targetEntity = b.Edge, laneIndexMap = new int2(a.Lane, b.Lane),
                carriagewayAndGroupIndexMap = new int4(a.Group, b.Group), lanePositionMap = new float3x2(a.LocalPosition, b.LocalPosition),
                method = method, isUnsafe = pair.Unsafe
            });
        }

        foreach (LaneKind kind in new[] { LaneKind.Bicycle })
        {
            var sources = endpoints.Values.Where(x => x.Kind == kind && x.Incoming).GroupBy(x => x.Edge)
                .ToDictionary(g => g.Key, g => g.OrderBy(x => x.Order).ThenBy(x => x.Lane).ToList());
            var targets = endpoints.Values.Where(x => x.Kind == kind && !x.Incoming).GroupBy(x => x.Edge)
                .ToDictionary(g => g.Key, g => g.OrderBy(x => x.Order).ThenBy(x => x.Lane).ToList());
            var ordered = movements.Values.Where(x => x.Kind == kind).OrderBy(x => x.Source).ThenBy(x => x.Target).ToArray();
            var specs = new List<MovementSpec>();
            foreach (var movement in ordered)
            {
                var from = sources[movement.Source]; var to = targets[movement.Target];
                float2 incoming = float2.zero, outgoing = float2.zero;
                foreach (var lane in from) incoming += lane.Direction;
                foreach (var lane in to) outgoing += lane.Direction;
                specs.Add(new MovementSpec(edges.IndexOf(movement.Source), edges.IndexOf(movement.Target), from.Count, to.Count,
                    JunctionPlan.TurnAngle(incoming.x, incoming.y, outgoing.x, outgoing.y)));
            }
            foreach (var pair in JunctionPlan.Build(specs))
            {
                var movement = ordered[pair.Movement];
                var a = sources[movement.Source][pair.Source]; var b = targets[movement.Target][pair.Target];
                PathMethod method = MixedLanePolicy.SharedMethods(movement.Methods, a.Methods, b.Methods);
                if (!MixedLanePolicy.CanBalance(kind, kind, method)) return Reject("incompatible-mode-gap", $"{node}, kind={kind}");
                AddConnection(plan, a, new GeneratedConnection {
                    sourceEntity = a.Edge, targetEntity = b.Edge, laneIndexMap = new int2(a.Lane, b.Lane),
                    carriagewayAndGroupIndexMap = new int4(a.Group, b.Group), lanePositionMap = new float3x2(a.LocalPosition, b.LocalPosition),
                    method = method, isUnsafe = pair.Unsafe
                });
            }
        }
        // Include all preserved source lanes in this test too: overriding a source
        // buffer must not erase a bike transition, bus exit or shared tram route.
        foreach (var source in originalPlan.Keys)
            if (!plan.ContainsKey(source)) return Reject("unconnected-incoming-lane", node.ToString());
        // A just-created arm can exist before its node lanes are available.
        // Do not accept a partial plan or a false already-balanced verdict.
        bool ordinaryOnly = endpoints.Values.All(x => x.Kind == LaneKind.General);
        foreach (var endpoint in endpoints.Values)
            if (ordinaryOnly && endpoint.Incoming && !plan.ContainsKey(endpoint))
                return Reject("incomplete-node-lanes", $"{node}, source={endpoint.Edge}, lane={endpoint.Lane}");
        var proposed = ConnectionSet(plan);
        var destinations = ordinaryOnly ? new HashSet<(Entity, int)>() : null;
        var preservedMethods = preserved.Count != 0 ? new Dictionary<(Entity, int, Entity, int), PathMethod>() : null;
        foreach (var connection in proposed)
        {
            destinations?.Add((connection.Item3, connection.Item4));
            if (preservedMethods == null) continue;
            var key = (connection.Item1, connection.Item2, connection.Item3, connection.Item4);
            preservedMethods.TryGetValue(key, out var methods);
            preservedMethods[key] = methods | connection.Item5;
        }
        foreach (var endpoint in endpoints.Values)
            if (ordinaryOnly && !endpoint.Incoming && !destinations.Contains((endpoint.Edge, endpoint.Lane)))
                return Reject("incomplete-node-lanes", $"{node}, target={endpoint.Edge}, lane={endpoint.Lane}");
        foreach (var connection in preserved)
        {
            var key = (connection.sourceEntity, connection.laneIndexMap.x, connection.targetEntity, connection.laneIndexMap.y);
            if (!preservedMethods.TryGetValue(key, out var methods) || (methods & connection.method) != connection.method)
                return Reject("preserved-connection-missing", node.ToString());
        }
        if (proposed.SetEquals(ConnectionSet(originalPlan))) return Reject("already-balanced", node.ToString());
        if (Protected(node)) return Reject("protected-before-commit", node.ToString());
        Commit(node, plan);
        if (Mod.Verbose) for (int i = 0; i < motorSpecs.Count; i++)
        {
            int movement = i;
            var key = motorKeys[i]; var spec = motorSpecs[i];
            var assigned = motorPlan.Where(p => p.Movement == movement).Select(p => p.Source).Distinct()
                .Select(index => motorSources[key.Item1][index].Lane).ToArray();
            Mod.Log.Info($"Lane allocation {node}: source={key.Item1}, target={key.Item2}, angle={spec.Angle * 180 / Math.PI:F1}, width={spec.Sources.Length}->{spec.Targets.Length}, assigned={assigned.Length}, sourceLanes=[{string.Join(",", assigned)}].");
        }
        Mod.Log.Info($"Balanced {node}: connections={proposed.Count}, roadMovements={motorMovements.Count}, busSources={motorSources.Values.Sum(lanes => lanes.Count(x => x.Kind == LaneKind.Bus))}, bikeMovements={movements.Values.Count(x => x.Kind == LaneKind.Bicycle)}. Rail and mode transitions preserved.");
        return true;
    }
}
