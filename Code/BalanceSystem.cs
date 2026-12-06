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
    private const int AlgorithmVersion = 5;
    private EntityQuery allNodes;
    private Entity lastTrafficSelection;
    private EntityQuery actionOverlay;
    private readonly ResetRebalanceGate<Entity> resetGate = new();
    private readonly SelectedVanillaGate<Entity> selectedVanillaGate = new();
    internal Entity OverlayRefresh { get; set; }
    private readonly SettledNodeQueue<Entity> pending = new();
    private readonly Dictionary<Entity, int> retries = new();
    private string lastReject;
    internal bool QueueEnabled => loaded && Mod.Settings != null && Mod.Settings.Enabled;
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
        internal LaneKind Kind;
        internal PathMethod Methods;
    }
    private sealed class Movement
    {
        internal Entity Source, Target;
        internal LaneKind Kind;
        internal PathMethod Methods;
    }

    protected override void OnCreate()
    {
        base.OnCreate();
        actionOverlay = GetEntityQuery(ComponentType.ReadOnly<Traffic.CommonData.ActionOverlayData>(), ComponentType.Exclude<Deleted>());
        allNodes = GetEntityQuery(ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<ConnectedEdge>(),
            ComponentType.ReadOnly<SubLane>(), ComponentType.Exclude<Temp>(), ComponentType.Exclude<Deleted>());

    }

    protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
    {
        base.OnGameLoadingComplete(purpose, mode);
        pending.Clear(); retries.Clear(); ClearGenerationTracking(); roadCommit.Clear(); fakePrefab = Entity.Null; lastTrafficSelection = Entity.Null;
        resetGate.Clear(); selectedVanillaGate.Clear(); OverlayRefresh = Entity.Null;
        loaded = mode == GameMode.Game;
        wasEnabled = false; applied = skipped = 0; skipReasons.Clear();
    }

    protected override void OnUpdate()
    {
        bool enabled = loaded && Mod.Settings != null && Mod.Settings.Enabled;
        if (!enabled) { pending.Clear(); retries.Clear(); ClearGenerationTracking(); roadCommit.Clear(); resetGate.Clear(); selectedVanillaGate.Clear(); OverlayRefresh = Entity.Null; wasEnabled = false; return; }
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

        // Committed road changes are collected AFTER lane generation. Debounce
        // for two frames; a still-active road tool must not block real nodes.
        var activeTool = World.GetOrCreateSystemManaged<ToolSystem>().activeTool;
        bool editing = !RoadUpdatePolicy.CanProcessCommitted(activeTool is DefaultToolSystem, activeTool is NetToolSystem);
        bool refreshAllowed = !editing || (activeTool is Traffic.Tools.LaneConnectorToolSystem laneTool &&
            laneTool.ToolMode == Traffic.Tools.LaneConnectorToolSystem.Mode.Default &&
            laneTool.ToolState == Traffic.Tools.LaneConnectorToolSystem.State.SelectingSourceConnector);
        int refreshes = refreshAllowed ? ApplyGenerationRefreshes() : 0;
        int count = Math.Min(8 - refreshes, pending.Count);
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
            if (selected != Entity.Null && EntityManager.Exists(selected))
            {
                bool resetAction = false;
                if (actionOverlay.CalculateEntityCount() == 1)
                {
                    var action = actionOverlay.GetSingleton<Traffic.CommonData.ActionOverlayData>();
                    resetAction = trafficTool.ToolMode == Traffic.Tools.LaneConnectorToolSystem.Mode.ApplyQuickModifications &&
                        action.entity == selected && action.mode == Traffic.UISystems.ModUISystem.ActionOverlayPreview.ResetToVanilla;
                }
                bool hasCustom = HasEffectiveOverrides(selected);
                bool idle = refreshes < 8 && trafficTool.ToolMode == Traffic.Tools.LaneConnectorToolSystem.Mode.Default &&
                    trafficTool.ToolState == Traffic.Tools.LaneConnectorToolSystem.State.SelectingSourceConnector;
                bool wasPending = resetGate.Pending;
                bool applyReset = resetGate.Observe(selected, resetAction, hasCustom, idle, UnityEngine.Time.frameCount);
                if (resetAction && !wasPending) Mod.Log.Info($"Observed Traffic Reset to vanilla for {selected}.");
                bool initializeVanilla = selectedVanillaGate.Observe(selected, hasCustom, idle,
                    resetGate.Pending || applyReset, UnityEngine.Time.frameCount);
                if (applyReset || initializeVanilla)
                {
                    Dependency.Complete();
                    try
                    {
                        if (TryBalance(selected))
                        {
                            applied++;
                            OverlayRefresh = selected;
                            Mod.Log.Info(applyReset
                                ? $"Rebalanced Traffic reset {selected} without leaving the lane connector tool."
                                : $"Initialized selected vanilla junction {selected}; empty Traffic placeholder is not a manual edit.");
                        }
                    }
                    catch (Exception ex) { Mod.Log.Error(ex, $"Selected Traffic junction update failed for {selected}."); }
                }
            }
            else { resetGate.Clear(); selectedVanillaGate.Clear(); }
        }
        else { lastTrafficSelection = Entity.Null; resetGate.Clear(); selectedVanillaGate.Clear(); }
        if (!editing)
        {
            Dependency.Complete();
            for (int i = 0; i < count; i++)
            {
                if (!pending.TryTake(UnityEngine.Time.frameCount, out Entity node)) break;
                // Tool Apply can commit a new edit earlier in THIS MainLoop.
                // Wait until the native modification pass has rebuilt that edit.
                if (!Protected(node) && RoadDirtyThisFrame(node))
                {
                    pending.Mark(node, UnityEngine.Time.frameCount);
                    continue;
                }
                lastReject = null;
                try
                {
                    if (TryBalance(node)) { applied++; retries.Remove(node); }
                    else
                    {
                        skipped++;
                        retries.TryGetValue(node, out int attempts);
                        if (RoadUpdatePolicy.CanRetry(lastReject, attempts))
                        {
                            retries[node] = attempts + 1;
                            pending.Mark(node, UnityEngine.Time.frameCount, 2 << attempts);
                            Mod.Log.Info($"Retry committed junction {node}: reason={lastReject}, attempt={attempts + 1}.");
                        }
                        else retries.Remove(node);
                    }
                }
                catch (Exception ex) { skipped++; retries.Remove(node); Mod.Log.Error(ex, $"Skipped node {node}: connection generation failed."); }
            }
            if (count > 0 && pending.Count == 0)
                Mod.Log.Info($"Scan completed. Changed={applied}, skipped={skipped}. Reasons: {string.Join(", ", skipReasons.OrderBy(x => x.Key).Select(x => $"{x.Key}={x.Value}"))}");
        }

    }

    private void AuditSelection(Entity node)
    {
        if (!EntityManager.Exists(node) || !EntityManager.HasBuffer<ConnectedEdge>(node)) return;
        Dependency.Complete();
        var roads = EntityManager.GetBuffer<ConnectedEdge>(node, true);
        Mod.Log.Info($"Selected {node}: edges={roads.Length}, protected={Protected(node)}, auto={EntityManager.HasComponent<AutomaticJunction>(node)}, custom={EntityManager.HasBuffer<ModifiedLaneConnections>(node)}, overrideSources={OverrideSourceCount(node)}.");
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

    private void Enqueue(Entity node) { pending.Mark(node, UnityEngine.Time.frameCount); }

    private bool RoadDirtyThisFrame(Entity node)
    {
        if (EntityManager.HasComponent<Created>(node) || EntityManager.HasComponent<Updated>(node)) return true;
        if (!EntityManager.HasBuffer<ConnectedEdge>(node)) return false;
        foreach (var road in EntityManager.GetBuffer<ConnectedEdge>(node, true))
            if (EntityManager.HasComponent<Created>(road.m_Edge) || EntityManager.HasComponent<Updated>(road.m_Edge)) return true;
        return false;
    }

    internal void QueueRoadChange(Entity node)
    {
        if (!QueueEnabled || Protected(node)) return;
        retries.Remove(node);
        bool added = pending.Mark(node, UnityEngine.Time.frameCount);
        if (added && EntityManager.HasBuffer<ConnectedEdge>(node))
        {
            int arms = EntityManager.GetBuffer<ConnectedEdge>(node, true).Length;
            if (arms >= 3 && arms <= 4)
                Mod.Log.Info($"Queued committed junction {node}: arms={arms}, after lane generation; no Traffic selection required.");
        }
    }

    private int OverrideSourceCount(Entity node) => EntityManager.HasBuffer<ModifiedLaneConnections>(node)
        ? EntityManager.GetBuffer<ModifiedLaneConnections>(node, true).Length : 0;

    private bool HasEffectiveOverrides(Entity node) => TrafficOverridePolicy.HasOverrides(OverrideSourceCount(node));

    private bool Protected(Entity node) => ProtectionReason(node) != null;

    private string ProtectionReason(Entity node)
    {
        if (!EntityManager.Exists(node)) return "missing-node";
        if (EntityManager.HasComponent<Deleted>(node)) return "deleted-node";
        if (EntityManager.HasComponent<Temp>(node)) return "preview-node";
        // Hidden is a rendering/preview flag on the REAL road, not a manual
        // connection setting. Like Game.Net.EdgeIterator's permanent-node
        // branch, read the committed entity even when its preview hides it.
        if (HasEffectiveOverrides(node) && !CanUpgradeAutomatic(node))
            return "existing-connection-settings";
        using var types = EntityManager.GetComponentTypes(node, Allocator.Temp);
        foreach (var type in types)
            if (type.GetManagedType()?.Name == "CustomLaneDirection") return "manual-lane-directions";
        return null;
    }

    private bool CanUpgradeAutomatic(Entity node)
    {
        return EntityManager.HasComponent<AutomaticJunction>(node) &&
            EntityManager.GetComponentData<AutomaticJunction>(node).AlgorithmVersion != AlgorithmVersion && MatchesAutomaticSnapshot(node);
    }

    private bool MatchesAutomaticSnapshot(Entity node)
    {
        if (!EntityManager.HasBuffer<AutomaticSource>(node) || !EntityManager.HasBuffer<ModifiedLaneConnections>(node)) return false;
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
        lastReject = reason;
        skipReasons.TryGetValue(reason, out int count);
        skipReasons[reason] = count + 1;
        // Up to four examples per reason per full scan, rather than logging every node.
        if (count < 4) Mod.Log.Info($"Skip example: {reason}; {detail}");
        return false;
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
            if (sourceEdge == targetEdge || !MixedLanePolicy.CanBalance(source.Kind, target.Kind, methods))
            {
                AddConnection(plan, source, original);
                preserved.Add(original);
                continue;
            }
            var key = (source.Kind, sourceEdge, targetEdge);
            if (!movements.TryGetValue(key, out var movement))
                movements.Add(key, movement = new Movement { Source = sourceEdge, Target = targetEdge, Kind = source.Kind });
            movement.Methods |= methods;
        }

        foreach (LaneKind kind in new[] { LaneKind.General, LaneKind.Bus, LaneKind.Bicycle })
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
        foreach (var endpoint in endpoints.Values)
            if (ordinaryOnly && !endpoint.Incoming &&
                !proposed.Any(p => p.Item3 == endpoint.Edge && p.Item4 == endpoint.Lane))
                return Reject("incomplete-node-lanes", $"{node}, target={endpoint.Edge}, lane={endpoint.Lane}");
        foreach (var connection in preserved)
            if (!proposed.Any(p => p.Item1 == connection.sourceEntity && p.Item2 == connection.laneIndexMap.x &&
                p.Item3 == connection.targetEntity && p.Item4 == connection.laneIndexMap.y && (p.Item5 & connection.method) == connection.method))
                return Reject("preserved-connection-missing", node.ToString());
        if (proposed.SetEquals(ConnectionSet(originalPlan))) return Reject("already-balanced", node.ToString());
        if (Protected(node)) return Reject("protected-before-commit", node.ToString());
        Commit(node, edges, plan);
        if (applied < 8) Mod.Log.Info($"Balanced {node}: connections={proposed.Count}, generalMovements={movements.Values.Count(x => x.Kind == LaneKind.General)}, busMovements={movements.Values.Count(x => x.Kind == LaneKind.Bus)}, bikeMovements={movements.Values.Count(x => x.Kind == LaneKind.Bicycle)}. Rail and mode transitions preserved.");
        return true;
    }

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
        int incomingGeneral = ends.Count(x => x.Kind == LaneKind.General && x.Incoming);
        int outgoingGeneral = ends.Count(x => x.Kind == LaneKind.General && !x.Incoming);
        if (incomingGeneral + outgoingGeneral > 0 && !RoadEligibility.IsOneWay(incomingGeneral, outgoingGeneral))
            return Reject("mixed-general-directions", edge.ToString());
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
        TrackGeneration(node);
    }
}
