using Game.Common;
using Game.Net;
using Game.Tools;
using Traffic.Components;
using Traffic.Components.LaneConnections;
using Unity.Collections;
using Unity.Entities;
using Edge = Game.Net.Edge;

namespace AutoLaneBalance;

public partial class BalanceSystem
{
    private int restoredVanilla, preservedOnRestore;

    // Runs BEFORE native lane generation, including while balancing is disabled.
    // The button captures candidates once; each is checked again immediately before
    // removal. No scan/retry/generation queue can add work back to this operation.
    private void ProcessVanillaRestore()
    {
        var operation = Mod.VanillaRestore;
        if (!operation.Requested && operation.Count == 0) return;
        try
        {
            EntityManager.CompleteAllTrackedJobs();
            if (operation.Requested)
            {
                using var nodes = automaticNodes.ToEntityArray(Allocator.Temp);
                operation.Begin(nodes);
                restoredVanilla = preservedOnRestore = 0;
                Mod.Log.Info($"Vanilla restore started: candidates={operation.Count}; automatic balancing is disabled.");
            }
            int count = System.Math.Min(MaxUpdatesPerFrame, operation.Count);
            for (int i = 0; i < count && operation.TryTake(out Entity node); i++)
            {
                if (!CanRestoreVanilla(node)) { preservedOnRestore++; continue; }
                RestoreVanilla(node);
                restoredVanilla++;
            }
            if (operation.Count == 0)
                Mod.Log.Info($"Vanilla restore completed: restored={restoredVanilla}, preserved={preservedOnRestore}. No automatic retries.");
        }
        catch (System.Exception ex)
        {
            operation.Cancel(); // Keep the used latch, and never retry this request.
            Mod.Log.Error(ex, "Vanilla restore stopped after an error; remaining work was cancelled.");
        }
    }

    private bool CanRestoreVanilla(Entity node)
    {
        if (!EntityManager.Exists(node) || EntityManager.HasComponent<Deleted>(node) || EntityManager.HasComponent<Temp>(node) ||
            !EntityManager.HasComponent<AutomaticJunction>(node) || !EntityManager.HasBuffer<ConnectedEdge>(node) ||
            HasManualLaneDirections(node) || !MatchesAutomaticSnapshot(node)) return false;
        foreach (var source in EntityManager.GetBuffer<ModifiedLaneConnections>(node, true))
        {
            Entity child = source.modifiedConnections;
            if (EntityManager.HasComponent<Deleted>(child) || !EntityManager.HasComponent<DataOwner>(child) ||
                EntityManager.GetComponentData<DataOwner>(child).entity != node) return false;
        }
        return true;
    }

    private void RestoreVanilla(Entity node)
    {
        using var commands = new EntityCommandBuffer(Allocator.Temp);
        foreach (var source in EntityManager.GetBuffer<ModifiedLaneConnections>(node, true))
            commands.AddComponent<Deleted>(source.modifiedConnections);
        commands.RemoveComponent<ModifiedLaneConnections>(node);
        commands.RemoveComponent<ModifiedConnections>(node);
        commands.RemoveComponent<AutomaticSource>(node);
        commands.RemoveComponent<AutomaticJunction>(node);
        // Match Traffic's reset: regenerate the node, adjoining roads and their
        // opposite endpoints so routing and approach arrows both return to vanilla.
        updateEntities.Clear(); updateEntities.Add(node);
        foreach (var road in EntityManager.GetBuffer<ConnectedEdge>(node, true))
        {
            updateEntities.Add(road.m_Edge);
            if (!EntityManager.HasComponent<Edge>(road.m_Edge)) continue;
            var edge = EntityManager.GetComponentData<Edge>(road.m_Edge);
            updateEntities.Add(edge.m_Start); updateEntities.Add(edge.m_End);
        }
        foreach (var entity in updateEntities)
            if (EntityManager.Exists(entity) && !EntityManager.HasComponent<Deleted>(entity) &&
                !EntityManager.HasComponent<Temp>(entity) && !EntityManager.HasComponent<Updated>(entity))
                commands.AddComponent<Updated>(entity);
        commands.Playback(EntityManager);
        if (tools.activeTool is Traffic.Tools.LaneConnectorToolSystem tool && tool.SelectedNode == node)
            OverlayRefresh = node;
    }
}
