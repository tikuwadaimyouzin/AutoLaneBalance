using System;
using System.Collections.Generic;
using System.Linq;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Traffic.Components.LaneConnections;
using Unity.Collections;
using Unity.Entities;
using SubLane = Game.Net.SubLane;

namespace AutoLaneBalance;

public partial class BalanceSystem : GameSystemBase
{
    private const int AlgorithmVersion = 16;
    private const int MaxUpdatesPerFrame = 8;
    private ToolSystem tools;
    private PrefabSystem prefabs;
    private readonly Dictionary<EntityArchetype, bool> manualDirectionArchetypes = new();
    private readonly Dictionary<Entity, ModifiedLaneConnections> snapshotSources = new();
    private readonly HashSet<Entity> snapshotChildren = new();
    private EntityQuery allNodes, automaticNodes;
    private Entity lastTrafficSelection;
    private EntityQuery actionOverlay;
    private readonly ResetRebalanceGate<Entity> resetGate = new();
    private readonly SelectedVanillaGate<Entity> selectedVanillaGate = new();
    internal Entity OverlayRefresh { get; set; }
    private readonly PendingNodeQueue<Entity> pending = new();
    private readonly Dictionary<Entity, int> retries = new();
    private string lastReject;
    internal bool QueueEnabled => loaded && Mod.Settings != null && Mod.Settings.Enabled;
    private bool loaded, wasEnabled;
    private Entity fakePrefab;
    private int applied, skipped;
    private int workBudget;
    private readonly Dictionary<string, int> skipReasons = new();

    protected override void OnCreate()
    {
        base.OnCreate();
        tools = World.GetOrCreateSystemManaged<ToolSystem>();
        actionOverlay = GetEntityQuery(ComponentType.ReadOnly<Traffic.CommonData.ActionOverlayData>(), ComponentType.Exclude<Deleted>());
        automaticNodes = GetEntityQuery(ComponentType.ReadOnly<AutomaticJunction>(), ComponentType.ReadOnly<AutomaticSource>(),
            ComponentType.ReadOnly<ModifiedLaneConnections>(), ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<ConnectedEdge>(),
            ComponentType.Exclude<Temp>(), ComponentType.Exclude<Deleted>());
        allNodes = GetEntityQuery(ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<ConnectedEdge>(),
            ComponentType.ReadOnly<SubLane>(), ComponentType.Exclude<Temp>(), ComponentType.Exclude<Deleted>());

    }

    protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
    {
        base.OnGameLoadingComplete(purpose, mode);
        manualDirectionArchetypes.Clear(); snapshotSources.Clear(); snapshotChildren.Clear();
        pending.Clear(); retries.Clear(); ClearGenerationTracking(); roadCommit.Clear(); fakePrefab = Entity.Null; lastTrafficSelection = Entity.Null;
        resetGate.Clear(); selectedVanillaGate.Clear(); OverlayRefresh = Entity.Null;
        Mod.VanillaRestore.Reset();
        loaded = mode == GameMode.Game;
        Mod.CityLoaded = loaded;
        wasEnabled = false; applied = skipped = 0; skipReasons.Clear();
    }

    protected override void OnUpdate()
    {
        bool enabled = loaded && Mod.Settings != null && Mod.Settings.Enabled;
        if (!enabled)
        {
            pending.Clear(); retries.Clear(); ClearGenerationTracking(); roadCommit.Clear();
            resetGate.Clear(); selectedVanillaGate.Clear(); OverlayRefresh = Entity.Null; wasEnabled = false;
            if (loaded && Mod.Settings != null) ProcessVanillaRestore();
            else Mod.VanillaRestore.Cancel();
            return;
        }
        if (Mod.VanillaRestore.Used) Mod.VanillaRestore.Reset();
        if (fakePrefab == Entity.Null)
        {
            prefabs ??= World.GetOrCreateSystemManaged<PrefabSystem>();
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

        // Before the native pipeline, request generation for the presets built
        // after its previous pass. Road analysis itself runs AFTER that pipeline.
        var activeTool = tools.activeTool;
        bool editing = !RoadUpdatePolicy.CanProcessCommitted(activeTool is DefaultToolSystem, activeTool is NetToolSystem, activeTool is BulldozeToolSystem);
        bool refreshAllowed = !editing || (activeTool is Traffic.Tools.LaneConnectorToolSystem laneTool &&
            laneTool.ToolMode == Traffic.Tools.LaneConnectorToolSystem.Mode.Default &&
            laneTool.ToolState == Traffic.Tools.LaneConnectorToolSystem.State.SelectingSourceConnector);
        int refreshes = refreshAllowed ? ApplyGenerationRefreshes() : 0;
        workBudget = MaxUpdatesPerFrame - refreshes;
        if (activeTool is Traffic.Tools.LaneConnectorToolSystem trafficTool) HandleTrafficTool(trafficTool, refreshes);
        else { lastTrafficSelection = Entity.Null; resetGate.Clear(); selectedVanillaGate.Clear(); }
    }

    // Called once after the native modification pipeline and its barriers.
    // No frame delay and no Created/Updated polling: geometry is ready here.
    internal void ProcessGeneratedRoadChanges()
    {
        if (pending.Count == 0 || workBudget <= 0 || !QueueEnabled || fakePrefab == Entity.Null) return;
        var tool = tools.activeTool;
        if (!RoadUpdatePolicy.CanProcessCommitted(tool is DefaultToolSystem, tool is NetToolSystem, tool is BulldozeToolSystem)) return;
        int count = Math.Min(workBudget, pending.Count);
        Dependency.Complete();
        for (int i = 0; i < count; i++)
        {
            if (!pending.TryTake(UnityEngine.Time.frameCount, out Entity node)) break;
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

    private void Enqueue(Entity node) { pending.Mark(node, UnityEngine.Time.frameCount); }

    internal void QueueRoadChange(Entity node)
    {
        if (!QueueEnabled || Protected(node)) return;
        retries.Remove(node);
        bool added = pending.Mark(node, UnityEngine.Time.frameCount);
        if (added && Mod.Verbose && EntityManager.HasBuffer<ConnectedEdge>(node))
        {
            int arms = EntityManager.GetBuffer<ConnectedEdge>(node, true).Length;
            if (arms >= 3 && arms <= 4)
                Mod.Log.Info($"Queued committed junction {node}: arms={arms}, after lane generation; no Traffic selection required.");
        }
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


}
