using System;
using System.Collections.Generic;
using System.Linq;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Net;
using Game.Pathfind;
using Game.Prefabs;
using Game.Tools;
using Traffic.Components;
using Traffic.Components.LaneConnections;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Edge = Game.Net.Edge;
using SubLane = Game.Net.SubLane;
using TrackLane = Game.Net.TrackLane;
using SecondaryLane = Game.Net.SecondaryLane;

namespace AutoLaneBalance;

public partial class BalanceSystem : GameSystemBase
{
    private const int AlgorithmVersion = 4;
    private EntityQuery allNodes, updatedNodes, updatedEdges;
    private Entity lastTrafficSelection;
    private readonly Queue<Entity> pending = new();
    private readonly HashSet<Entity> queued = new();
    private bool loaded, wasEnabled;
    private Entity fakePrefab;
    private int applied, skipped;
    private readonly Dictionary<string, int> skipReasons = new();

    private sealed class Endpoint
    {
        internal Entity Edge;
        internal int Lane;
        internal int2 Group;
        internal float3 LocalPosition, Position;
        internal float2 Direction;
        internal float Order;
        internal bool Incoming;
    }
    private sealed class Movement
    {
        internal Entity Source, Target;
    }

    protected override void OnCreate()
    {
        base.OnCreate();
        allNodes = GetEntityQuery(ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<ConnectedEdge>(),
            ComponentType.ReadOnly<SubLane>(), ComponentType.Exclude<Temp>(), ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Hidden>());
        updatedNodes = GetEntityQuery(new EntityQueryDesc {
            All = new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<ConnectedEdge>() },
            Any = new[] { ComponentType.ReadOnly<Updated>(), ComponentType.ReadOnly<Created>() },
            None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Hidden>() }
        });
        updatedEdges = GetEntityQuery(new EntityQueryDesc {
            All = new[] { ComponentType.ReadOnly<Edge>() },
            Any = new[] { ComponentType.ReadOnly<Updated>(), ComponentType.ReadOnly<Created>() },
            None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Hidden>() }
        });
    }

    protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
    {
        base.OnGameLoadingComplete(purpose, mode);
        pending.Clear(); queued.Clear(); fakePrefab = Entity.Null; lastTrafficSelection = Entity.Null;
        loaded = mode == GameMode.Game;
        wasEnabled = false; applied = skipped = 0; skipReasons.Clear();
    }

    protected override void OnUpdate()
    {
        bool enabled = loaded && Mod.Settings != null && Mod.Settings.Enabled;
        if (!enabled) { pending.Clear(); queued.Clear(); wasEnabled = false; return; }
        if (fakePrefab == Entity.Null)
        {
            var prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            if (!prefabs.TryGetPrefab(new PrefabID("FakePrefab", "Traffic.FakePrefab"), out PrefabBase prefab)
                || !prefabs.TryGetEntity(prefab, out fakePrefab)) return;
        }
        if (!wasEnabled || Mod.ScanRequested)
        {
            Mod.ScanRequested = false;
            applied = skipped = 0; skipReasons.Clear();
            using var nodes = allNodes.ToEntityArray(Allocator.Temp);
            foreach (var node in nodes) Enqueue(node);
            Mod.Log.Info($"Queued scan: {nodes.Length} nodes. Existing custom connections will be skipped.");
        }
        wasEnabled = true;

        // Only process candidates collected in earlier updates; lane geometry has
        // had an opportunity to settle after a road modification.
        int count = Math.Min(8, pending.Count);
        var activeTool = World.GetOrCreateSystemManaged<ToolSystem>().activeTool;
        bool editing = !(activeTool is DefaultToolSystem);
        if (activeTool is Traffic.Tools.LaneConnectorToolSystem trafficTool)
        {
            Entity selected = trafficTool.SelectedNode;
            if (selected != Entity.Null && selected != lastTrafficSelection)
            {
                lastTrafficSelection = selected;
                AuditSelection(selected);
                Enqueue(selected);
                Mod.Log.Info($"Queued Traffic selection {selected}; analysis waits until the default tool is active.");
            }
        }
        else lastTrafficSelection = Entity.Null;
        if (!editing)
        {
            Dependency.Complete();
            for (int i = 0; i < count; i++)
            {
                Entity node = pending.Dequeue(); queued.Remove(node);
                try { if (TryBalance(node)) applied++; else skipped++; }
                catch (Exception ex) { skipped++; Mod.Log.Error(ex, $"Skipped node {node}: connection generation failed."); }
            }
            if (count > 0 && pending.Count == 0)
                Mod.Log.Info($"Scan completed. Changed={applied}, skipped={skipped}. Reasons: {string.Join(", ", skipReasons.OrderBy(x => x.Key).Select(x => $"{x.Key}={x.Value}"))}");
        }
        using var updated = updatedNodes.ToEntityArray(Allocator.Temp);
        foreach (var node in updated)
            if (!Protected(node)) Enqueue(node);
        // Some road changes dirty only the road entity, not its endpoint nodes.
        using var dirtyEdges = updatedEdges.ToEntityArray(Allocator.Temp);
        foreach (var edge in dirtyEdges)
        {
            var data = EntityManager.GetComponentData<Edge>(edge);
            if (!Protected(data.m_Start)) Enqueue(data.m_Start);
            if (!Protected(data.m_End)) Enqueue(data.m_End);
        }
    }

    private void AuditSelection(Entity node)
    {
        if (!EntityManager.Exists(node) || !EntityManager.HasBuffer<ConnectedEdge>(node)) return;
        Dependency.Complete();
        var roads = EntityManager.GetBuffer<ConnectedEdge>(node, true);
        Mod.Log.Info($"Selected {node}: edges={roads.Length}, protected={Protected(node)}, auto={EntityManager.HasComponent<AutomaticJunction>(node)}, custom={EntityManager.HasBuffer<ModifiedLaneConnections>(node)}.");
        foreach (var road in roads)
        {
            Entity edge = road.m_Edge;
            if (!EntityManager.HasComponent<Edge>(edge) || !EntityManager.HasBuffer<SubLane>(edge)) continue;
            var data = EntityManager.GetComponentData<Edge>(edge);
            float endpoint = data.m_End == node ? 1f : 0f;
            int incoming = 0, outgoing = 0;
            foreach (var sub in EntityManager.GetBuffer<SubLane>(edge, true))
            {
                Entity lane = sub.m_SubLane;
                if (!EntityManager.HasComponent<Game.Net.CarLane>(lane) || !EntityManager.HasComponent<EdgeLane>(lane) ||
                    EntityManager.HasComponent<MasterLane>(lane) || EntityManager.HasComponent<SecondaryLane>(lane)) continue;
                var delta = EntityManager.GetComponentData<EdgeLane>(lane).m_EdgeDelta;
                if (delta.y == endpoint) incoming++;
                if (delta.x == endpoint) outgoing++;
            }
            string prefab = "unknown";
            if (EntityManager.HasComponent<PrefabRef>(edge))
            {
                var reference = EntityManager.GetComponentData<PrefabRef>(edge);
                if (World.GetOrCreateSystemManaged<PrefabSystem>().TryGetPrefab<PrefabBase>(reference, out var value)) prefab = value.name;
            }
            Mod.Log.Info($"Selected road {edge}: prefab={prefab}, isEnd={data.m_End == node}, incoming={incoming}, outgoing={outgoing}.");
        }
    }

    private void Enqueue(Entity node) { if (queued.Add(node)) pending.Enqueue(node); }

    private bool Protected(Entity node)
    {
        if (!EntityManager.Exists(node) || EntityManager.HasComponent<Deleted>(node)
            || EntityManager.HasComponent<Temp>(node) || EntityManager.HasComponent<Hidden>(node)) return true;
        if ((EntityManager.HasComponent<ModifiedConnections>(node) || EntityManager.HasBuffer<ModifiedLaneConnections>(node)) &&
            !CanUpgradeAutomatic(node)) return true;
        using var types = EntityManager.GetComponentTypes(node, Allocator.Temp);
        foreach (var type in types)
            if (type.GetManagedType()?.Name == "CustomLaneDirection") return true;
        return false;
    }

    private bool CanUpgradeAutomatic(Entity node)
    {
        if (!EntityManager.HasComponent<AutomaticJunction>(node) ||
            EntityManager.GetComponentData<AutomaticJunction>(node).AlgorithmVersion == AlgorithmVersion ||
            !EntityManager.HasBuffer<AutomaticSource>(node) || !EntityManager.HasBuffer<ModifiedLaneConnections>(node)) return false;
        var current = EntityManager.GetBuffer<ModifiedLaneConnections>(node, true);
        var saved = EntityManager.GetBuffer<AutomaticSource>(node, true);
        if (saved.Length == 0 || saved.Length != current.Length) return false;
        var visited = new HashSet<Entity>();
        foreach (var source in saved)
        {
            var a = source.Value;
            if (!visited.Add(a.modifiedConnections)) return false;
            bool found = false;
            foreach (var b in current)
                if (a.edgeEntity == b.edgeEntity && a.laneIndex == b.laneIndex &&
                    a.modifiedConnections == b.modifiedConnections && math.all(a.carriagewayAndGroup == b.carriagewayAndGroup) &&
                    math.all(a.lanePosition == b.lanePosition)) { found = true; break; }
            if (!found || !EntityManager.HasBuffer<GeneratedConnection>(a.modifiedConnections) ||
                !EntityManager.HasBuffer<AutomaticConnection>(a.modifiedConnections)) return false;
            var connections = EntityManager.GetBuffer<GeneratedConnection>(a.modifiedConnections, true);
            var original = EntityManager.GetBuffer<AutomaticConnection>(a.modifiedConnections, true);
            if (connections.Length != original.Length) return false;
            for (int i = 0; i < connections.Length; i++)
                if (!connections[i].Equals(original[i].Value)) return false;
        }
        return true;
    }

    private bool Reject(string reason, string detail = null)
    {
        skipReasons.TryGetValue(reason, out int count);
        skipReasons[reason] = count + 1;
        // Up to four examples per reason per full scan, rather than logging every node.
        if (count < 4) Mod.Log.Info($"Skip example: {reason}; {detail}");
        return false;
    }

    private bool TryBalance(Entity node)
    {
        if (Protected(node)) return Reject("protected-or-unavailable", node.ToString());
        if (!EntityManager.HasBuffer<ConnectedEdge>(node) || !EntityManager.HasBuffer<SubLane>(node)) return Reject("missing-node-buffers", node.ToString());
        var attached = EntityManager.GetBuffer<ConnectedEdge>(node, true);
        if (attached.Length < 3 || attached.Length > 4) return Reject("not-3-or-4-arm", $"{node}, edges={attached.Length}");
        var sources = new Dictionary<Entity, List<Endpoint>>();
        var targets = new Dictionary<Entity, List<Endpoint>>();
        var edges = new List<Entity>();
        foreach (var edge in attached)
        {
            if (edges.Contains(edge.m_Edge)) return Reject("duplicate-edge", node.ToString());
            if (!ReadEdge(node, edge.m_Edge, out var ends)) return false;
            edges.Add(edge.m_Edge);
            var destination = ends[0].Incoming ? sources : targets;
            destination.Add(edge.m_Edge, ends);
        }
        if (sources.Count == 0 || targets.Count == 0) return Reject("missing-in-or-out", node.ToString());

        var movements = new Dictionary<(Entity, Entity), Movement>();
        var original = new HashSet<(Entity, int, Entity, int, bool)>();
        var nodeLanes = EntityManager.GetBuffer<SubLane>(node, true);
        foreach (var entry in nodeLanes)
        {
            Entity e = entry.m_SubLane;
            if (EntityManager.HasComponent<MasterLane>(e) || EntityManager.HasComponent<SecondaryLane>(e)) continue;
            if (EntityManager.HasComponent<TrackLane>(e)) return Reject("node-track", node.ToString());
            if (!EntityManager.HasComponent<Game.Net.CarLane>(e)) continue;
            var car = EntityManager.GetComponentData<Game.Net.CarLane>(e);
            // Vanilla retains forbidden connection geometry. It is not a permitted
            // movement, and must neither veto other directions nor become enabled.
            if ((car.m_Flags & CarLaneFlags.Forbidden) != 0) continue;
            if (!RoadEligibility.SupportsNodeLane(car.m_Flags))
                return Reject("unsupported-node-lane", $"{node}, flags={car.m_Flags}");
            var lane = EntityManager.GetComponentData<Lane>(e);
            Entity source = Traffic.Systems.Helpers.NetUtils.FindEdge(attached, lane.m_StartNode);
            Entity target = Traffic.Systems.Helpers.NetUtils.FindEdge(attached, lane.m_EndNode);
            if (source == Entity.Null || target == Entity.Null || source == target) return Reject("unmatched-node-lane", $"{node}, lane={e}");
            if (!sources.ContainsKey(source) || !targets.ContainsKey(target)) return Reject("inconsistent-direction", node.ToString());
            var key = (source, target);
            if (!movements.TryGetValue(key, out var movement))
                movements.Add(key, movement = new Movement { Source = source, Target = target });
            original.Add((source, lane.m_StartNode.GetLaneIndex() & 0xff, target, lane.m_EndNode.GetLaneIndex() & 0xff, (car.m_Flags & CarLaneFlags.Unsafe) != 0));
        }
        if (movements.Count == 0) return Reject("no-permitted-movements", node.ToString());

        var plan = new Dictionary<Endpoint, List<GeneratedConnection>>();
        var proposed = new HashSet<(Entity, int, Entity, int, bool)>();
        var orderedMovements = movements.Values.OrderBy(x => x.Source).ThenBy(x => x.Target).ToArray();
        var specs = new List<MovementSpec>();
        foreach (var movement in orderedMovements)
        {
            var from = sources[movement.Source]; var to = targets[movement.Target];
            float2 incoming = float2.zero, outgoing = float2.zero;
            foreach (var lane in from) incoming += lane.Direction;
            foreach (var lane in to) outgoing += lane.Direction;
            double angle = JunctionPlan.TurnAngle(incoming.x, incoming.y, outgoing.x, outgoing.y);
            specs.Add(new MovementSpec(edges.IndexOf(movement.Source), edges.IndexOf(movement.Target), from.Count, to.Count, angle));
        }
        foreach (var pair in JunctionPlan.Build(specs))
        {
            var movement = orderedMovements[pair.Movement];
            var a = sources[movement.Source][pair.Source]; var b = targets[movement.Target][pair.Target];
            if (!plan.TryGetValue(a, out var list)) plan.Add(a, list = new List<GeneratedConnection>());
            list.Add(new GeneratedConnection {
                sourceEntity = a.Edge, targetEntity = b.Edge, laneIndexMap = new int2(a.Lane, b.Lane),
                carriagewayAndGroupIndexMap = new int4(a.Group, b.Group), lanePositionMap = new float3x2(a.LocalPosition, b.LocalPosition),
                method = PathMethod.Road, isUnsafe = pair.Unsafe
            });
            proposed.Add((a.Edge, a.Lane, b.Edge, b.Lane, pair.Unsafe));
        }
        // Every incoming lane must retain a way out. No-op intersections need no
        // custom data and stay fully vanilla-editable.
        foreach (var from in sources.Values) foreach (var a in from) if (!plan.ContainsKey(a)) return Reject("unconnected-incoming-lane", node.ToString());
        if (proposed.SetEquals(original)) return Reject("already-balanced", node.ToString());
        if (Protected(node)) return Reject("protected-before-commit", node.ToString());
        Commit(node, edges, plan);
        if (applied < 8)
            Mod.Log.Info($"Balanced {node}: incoming=[{string.Join(",", sources.Values.Select(x => x.Count))}], outgoing=[{string.Join(",", targets.Values.Select(x => x.Count))}], connections={proposed.Count}.");
        return true;
    }

    private bool ReadEdge(Entity node, Entity edge, out List<Endpoint> ends)
    {
        ends = new List<Endpoint>();
        if (!EntityManager.Exists(edge) || EntityManager.HasComponent<Temp>(edge) || EntityManager.HasComponent<Deleted>(edge)
            || !EntityManager.HasComponent<Edge>(edge) || !EntityManager.HasComponent<Composition>(edge)
            || !EntityManager.HasBuffer<SubLane>(edge)) return Reject("missing-edge-data", edge.ToString());
        var data = EntityManager.GetComponentData<Edge>(edge);
        if (data.m_Start != node && data.m_End != node) return Reject("detached-edge", edge.ToString());
        bool isEnd = data.m_End == node;
        var comp = EntityManager.GetComponentData<Composition>(edge);
        if (!EntityManager.HasBuffer<NetCompositionLane>(comp.m_Edge)) return Reject("missing-composition", edge.ToString());
        var flags = EntityManager.GetComponentData<NetCompositionData>(isEnd ? comp.m_EndNode : comp.m_StartNode).m_Flags;
        if ((flags.m_General & (CompositionFlags.General.Roundabout | CompositionFlags.General.LevelCrossing | CompositionFlags.General.Elevated | CompositionFlags.General.Tunnel)) != 0) return Reject("unsupported-structure", $"{edge}, flags={flags.m_General}");
        var forbidden = CompositionFlags.Side.ForbidLeftTurn | CompositionFlags.Side.ForbidRightTurn | CompositionFlags.Side.ForbidStraight;
        if (((flags.m_Left | flags.m_Right) & forbidden) != 0) return Reject("turn-restrictions", edge.ToString());
        var composition = EntityManager.GetBuffer<NetCompositionLane>(comp.m_Edge, true);
        int expectedLanes = 0;
        var carriageways = new HashSet<int>();
        foreach (var c in composition)
        {
            if ((c.m_Flags & LaneFlags.Track) != 0) return Reject("composition-track", edge.ToString());
            if ((c.m_Flags & LaneFlags.Road) == 0 || (c.m_Flags & LaneFlags.Master) != 0) continue;
            if ((c.m_Flags & (LaneFlags.Twoway | LaneFlags.PublicOnly | LaneFlags.BicyclesOnly | LaneFlags.FindAnchor | LaneFlags.Underground | LaneFlags.OnWater)) != 0) return Reject("unsupported-composition-lane", $"{edge}, lane={c.m_Index}, flags={c.m_Flags}");
            // SeparatedCarriageways is also set on ordinary one-way roads.
            // Count actual motor carriageways instead of rejecting that flag.
            carriageways.Add(c.m_Carriageway);
            expectedLanes++;
        }
        if (carriageways.Count != 1) return Reject("multiple-or-no-carriageways", $"{edge}, count={carriageways.Count}");
        var seen = new HashSet<int>();
        foreach (var sub in EntityManager.GetBuffer<SubLane>(edge, true))
        {
            Entity e = sub.m_SubLane;
            if (EntityManager.HasComponent<MasterLane>(e) || EntityManager.HasComponent<SecondaryLane>(e)
                || !EntityManager.HasComponent<Game.Net.CarLane>(e) || !EntityManager.HasComponent<EdgeLane>(e)) continue;
            var car = EntityManager.GetComponentData<Game.Net.CarLane>(e);
            if (!RoadEligibility.SupportsEdgeLane(car.m_Flags)) return Reject("unsupported-edge-lane", $"{edge}, flags={car.m_Flags}");
            float endpoint = isEnd ? 1f : 0f;
            var delta = EntityManager.GetComponentData<EdgeLane>(e).m_EdgeDelta;
            bool incoming = delta.y == endpoint, outgoing = delta.x == endpoint;
            if (incoming == outgoing) continue;
            var lane = EntityManager.GetComponentData<Lane>(e);
            int index = (incoming ? lane.m_EndNode : lane.m_StartNode).GetLaneIndex() & 0xff;
            if (index >= composition.Length || !seen.Add(index)) return Reject("invalid-lane-index", $"{edge}, lane={index}");
            var c = composition[index];
            if ((c.m_Flags & LaneFlags.Road) == 0) return Reject("non-road-endpoint", $"{edge}, lane={index}");
            var curve = EntityManager.GetComponentData<Curve>(e).m_Bezier;
            float3 position = incoming ? curve.d : curve.a;
            float3 direction = incoming ? curve.d - curve.c : curve.b - curve.a;
            if (math.lengthsq(direction.xz) < 0.0001f) return Reject("degenerate-lane", $"{edge}, lane={index}");
            var center = EntityManager.GetComponentData<Node>(node).m_Position;
            var right = new float2(direction.z, -direction.x);
            var local = c.m_Position; if (!isEnd) local.x = -local.x;
            ends.Add(new Endpoint { Edge = edge, Lane = index, Group = new int2(c.m_Carriageway, c.m_Group),
                LocalPosition = local, Position = position, Direction = math.normalize(direction.xz), Incoming = incoming, Order = math.dot(position.xz - center.xz, math.normalize(right)) });
        }
        if (ends.Count != expectedLanes || ends.Count < 1 || ends.Count > LanePlan.MaxLanes) return Reject("endpoint-count-mismatch", $"{edge}, found={ends.Count}, expected={expectedLanes}");
        int incomingCount = ends.Count(x => x.Incoming);
        if (!RoadEligibility.IsOneWay(incomingCount, ends.Count - incomingCount))
            return Reject("mixed-edge-directions", $"{edge}, incoming={incomingCount}, outgoing={ends.Count - incomingCount}");
        ends.Sort((a, b) => a.Order != b.Order ? a.Order.CompareTo(b.Order) : a.Lane.CompareTo(b.Lane));
        return true;
    }

    private void Commit(Entity node, List<Entity> edges, Dictionary<Endpoint, List<GeneratedConnection>> plan)
    {
        using var commands = new EntityCommandBuffer(Allocator.Temp);
        if (EntityManager.HasBuffer<ModifiedLaneConnections>(node))
            foreach (var old in EntityManager.GetBuffer<ModifiedLaneConnections>(node, true))
                if (EntityManager.Exists(old.modifiedConnections) && !EntityManager.HasComponent<Deleted>(old.modifiedConnections))
                    commands.AddComponent<Deleted>(old.modifiedConnections);
        commands.AddComponent<ModifiedConnections>(node);
        var modifications = EntityManager.HasBuffer<ModifiedLaneConnections>(node)
            ? commands.SetBuffer<ModifiedLaneConnections>(node) : commands.AddBuffer<ModifiedLaneConnections>(node);
        var sourceSnapshots = EntityManager.HasBuffer<AutomaticSource>(node)
            ? commands.SetBuffer<AutomaticSource>(node) : commands.AddBuffer<AutomaticSource>(node);
        var marker = new AutomaticJunction { AlgorithmVersion = AlgorithmVersion };
        if (EntityManager.HasComponent<AutomaticJunction>(node)) commands.SetComponent(node, marker);
        else commands.AddComponent(node, marker);
        var ordered = new List<Endpoint>(plan.Keys);
        ordered.Sort((a, b) => a.Edge != b.Edge ? a.Edge.CompareTo(b.Edge) : a.Lane.CompareTo(b.Lane));
        foreach (var a in ordered)
        {
            Entity child = commands.CreateEntity();
            commands.AddComponent(child, new DataOwner(node));
            commands.AddComponent(child, new PrefabRef(fakePrefab));
            var connections = commands.AddBuffer<GeneratedConnection>(child);
            plan[a].Sort((x, y) => x.targetEntity != y.targetEntity ? x.targetEntity.CompareTo(y.targetEntity) : x.laneIndexMap.y.CompareTo(y.laneIndexMap.y));
            var connectionSnapshots = commands.AddBuffer<AutomaticConnection>(child);
            foreach (var connection in plan[a])
            {
                connections.Add(connection);
                connectionSnapshots.Add(new AutomaticConnection { Value = connection });
            }
            var modification = new ModifiedLaneConnections { edgeEntity = a.Edge, laneIndex = a.Lane,
                lanePosition = a.LocalPosition, carriagewayAndGroup = a.Group, modifiedConnections = child };
            modifications.Add(modification);
            sourceSnapshots.Add(new AutomaticSource { Value = modification });
        }
        var update = new HashSet<Entity> { node };
        foreach (var edge in edges)
        {
            update.Add(edge);
            var data = EntityManager.GetComponentData<Edge>(edge);
            update.Add(data.m_Start); update.Add(data.m_End);
        }
        foreach (var entity in update)
            if (EntityManager.Exists(entity) && !EntityManager.HasComponent<Updated>(entity)) commands.AddComponent<Updated>(entity);
        commands.Playback(EntityManager);
    }
}
