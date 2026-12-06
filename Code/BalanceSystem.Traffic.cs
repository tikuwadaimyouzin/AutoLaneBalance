using System;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Entities;
using Traffic.Components.LaneConnections;
using Edge = Game.Net.Edge;
using SubLane = Game.Net.SubLane;
using SecondaryLane = Game.Net.SecondaryLane;

namespace AutoLaneBalance;

public partial class BalanceSystem
{
    private void HandleTrafficTool(Traffic.Tools.LaneConnectorToolSystem trafficTool, int refreshes)
    {
        Entity selected = trafficTool.SelectedNode;
        if (selected != Entity.Null && selected != lastTrafficSelection)
        {
            lastTrafficSelection = selected;
            if (Mod.Verbose) AuditSelection(selected);
            Enqueue(selected);
            if (Mod.Verbose) Mod.Log.Info($"Queued Traffic selection {selected}; idle selection is handled after Traffic editing settles.");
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
            bool idle = refreshes < MaxUpdatesPerFrame && trafficTool.ToolMode == Traffic.Tools.LaneConnectorToolSystem.Mode.Default &&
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
                if (prefabs.TryGetPrefab<PrefabBase>(reference, out var value)) prefab = value.name;
            }
            Mod.Log.Info($"Selected road {edge}: prefab={prefab}, isEnd={data.m_End == node}, incoming={incoming}, outgoing={outgoing}.");
        }
    }
}
