using System.Collections.Generic;
using System.Linq;
using Game.Common;
using Game.Net;
using Game.Pathfind;
using Game.Tools;
using Traffic.Components.LaneConnections;
using Unity.Collections;
using Unity.Entities;
using Edge = Game.Net.Edge;

namespace AutoLaneBalance;

public partial class BalanceSystem
{
    private const int MaxGenerationRefreshes = 2;
    private readonly HashSet<Entity> verifyGeneration = new();
    private readonly HashSet<Entity> refreshGeneration = new();
    private readonly Dictionary<Entity, int> generationAttempts = new();

    private void ClearGenerationTracking()
    { verifyGeneration.Clear(); refreshGeneration.Clear(); generationAttempts.Clear(); }
    private void TrackGeneration(Entity node)
    {
        verifyGeneration.Add(node);
        refreshGeneration.Add(node);
        generationAttempts[node] = 0;
    }
    private void StopTrackingGeneration(Entity node)
    { verifyGeneration.Remove(node); refreshGeneration.Remove(node); generationAttempts.Remove(node); }
    private bool CanVerifyGeneration(Entity node) => EntityManager.Exists(node) &&
        !EntityManager.HasComponent<Deleted>(node) && !EntityManager.HasComponent<Temp>(node) &&
        EntityManager.HasComponent<AutomaticJunction>(node) &&
        EntityManager.GetComponentData<AutomaticJunction>(node).AlgorithmVersion == AlgorithmVersion &&
        EntityManager.HasBuffer<SubLane>(node) && EntityManager.HasBuffer<ConnectedEdge>(node) && MatchesAutomaticSnapshot(node);

    private int ApplyGenerationRefreshes()
    {
        int count = 0;
        foreach (var node in refreshGeneration.ToArray())
        {
            if (count >= 8) break;
            if (!CanVerifyGeneration(node)) { StopTrackingGeneration(node); continue; }
            using var commands = new EntityCommandBuffer(Allocator.Temp);
            var update = new HashSet<Entity> { node };
            foreach (var road in EntityManager.GetBuffer<ConnectedEdge>(node, true))
            {
                update.Add(road.m_Edge);
                if (EntityManager.HasComponent<Edge>(road.m_Edge))
                {
                    var edge = EntityManager.GetComponentData<Edge>(road.m_Edge);
                    update.Add(edge.m_Start); update.Add(edge.m_End);
                }
            }
            foreach (var entity in update)
                if (EntityManager.Exists(entity) && !EntityManager.HasComponent<Deleted>(entity) &&
                    !EntityManager.HasComponent<Temp>(entity) && !EntityManager.HasComponent<Updated>(entity))
                    commands.AddComponent<Updated>(entity);
            commands.Playback(EntityManager);
            refreshGeneration.Remove(node);
            // Refresh Traffic's selected view in the SAME pass as real lanes.
            if (World.GetOrCreateSystemManaged<ToolSystem>().activeTool is Traffic.Tools.LaneConnectorToolSystem tool &&
                tool.SelectedNode == node) OverlayRefresh = node;
            count++;
            Mod.Log.Info($"Requested lane regeneration for {node} before the main modification pipeline.");
        }
        return count;
    }

    internal void VerifyGeneratedLanes()
    {
        if (verifyGeneration.Count == 0) return;
        Dependency.Complete();
        foreach (var node in verifyGeneration.ToArray())
        {
            if (!CanVerifyGeneration(node))
            {
                Mod.Log.Info($"Stopped lane verification for {node}: node or automatic data changed; preserving current data.");
                StopTrackingGeneration(node);
                continue;
            }
            if (refreshGeneration.Contains(node)) continue;
            var expected = new Dictionary<(Entity, int, Entity, int), PathMethod>();
            foreach (var source in EntityManager.GetBuffer<ModifiedLaneConnections>(node, true))
                foreach (var connection in EntityManager.GetBuffer<GeneratedConnection>(source.modifiedConnections, true))
                {
                    var key = (connection.sourceEntity, connection.laneIndexMap.x, connection.targetEntity, connection.laneIndexMap.y);
                    expected.TryGetValue(key, out var methods);
                    expected[key] = methods | connection.method;
                }
            var actual = new Dictionary<(Entity, int, Entity, int), PathMethod>();
            var edges = EntityManager.GetBuffer<ConnectedEdge>(node, true);
            foreach (var entry in EntityManager.GetBuffer<SubLane>(node, true))
            {
                Entity entity = entry.m_SubLane;
                if (EntityManager.HasComponent<MasterLane>(entity) || !EntityManager.HasComponent<Lane>(entity)) continue;
                bool forbidden = EntityManager.HasComponent<CarLane>(entity) &&
                    (EntityManager.GetComponentData<CarLane>(entity).m_Flags & CarLaneFlags.Forbidden) != 0;
                PathMethod methods = MixedLanePolicy.PermittedMethods(entry.m_PathMethods, forbidden);
                if (methods == 0) continue;
                var lane = EntityManager.GetComponentData<Lane>(entity);
                Entity source = Traffic.Systems.Helpers.NetUtils.FindEdge(edges, lane.m_StartNode);
                Entity target = Traffic.Systems.Helpers.NetUtils.FindEdge(edges, lane.m_EndNode);
                var key = (source, lane.m_StartNode.GetLaneIndex() & 0xff, target, lane.m_EndNode.GetLaneIndex() & 0xff);
                actual.TryGetValue(key, out var existing);
                actual[key] = existing | methods;
            }
            int missing = ConnectionCoverage.CountMissing(expected, actual);
            if (missing == 0)
            {
                Mod.Log.Info($"Verified generated lanes for {node}: expected={expected.Count}, actual={actual.Count}. No further road event needed.");
                StopTrackingGeneration(node);
                continue;
            }
            generationAttempts.TryGetValue(node, out int attempts);
            if (attempts < MaxGenerationRefreshes)
            {
                generationAttempts[node] = attempts + 1;
                refreshGeneration.Add(node);
                Mod.Log.Info($"Lane verification pending for {node}: missing={missing}/{expected.Count}, regeneration={attempts + 1}.");
            }
            else
            {
                Mod.Log.Warn($"Lane verification stopped for {node}: missing={missing}/{expected.Count} after {attempts} regenerations.");
                StopTrackingGeneration(node);
            }
        }
    }
}
