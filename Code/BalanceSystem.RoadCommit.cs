using System.Collections.Generic;
using Game.Common;
using Game.Net;
using Game.Tools;
using Traffic.Components;
using Traffic.Components.LaneConnections;
using Unity.Collections;
using Unity.Entities;

namespace AutoLaneBalance;

public partial class BalanceSystem
{
    private readonly RoadCommitGate<Entity> roadCommit = new();
    private readonly Dictionary<Entity, RoadCommitSources<Entity>> commitSources = new();
    internal void BeginRoadCommit(int frame, bool apply)
    { commitSources.Clear(); roadCommit.Begin(frame, apply); }
    internal bool IsRoadCommit(int frame) => roadCommit.IsCommit(frame);

    internal void AuthorizeAutomaticRoadCommit(Entity node, Entity replacement)
    {
        if (!EntityManager.Exists(node) || EntityManager.HasComponent<Temp>(node) || EntityManager.HasComponent<Deleted>(node) ||
            !EntityManager.HasComponent<AutomaticJunction>(node)) return;
        if (commitSources.TryGetValue(node, out var existing))
        {
            if (replacement != Entity.Null)
            {
                commitSources[replacement] = existing;
                roadCommit.AuthorizeAutomatic(replacement, true);
            }
            return;
        }
        if (!MatchesAutomaticSnapshot(node))
        {
            Mod.Log.Info($"Road Apply preserves {node}: automatic snapshot no longer matches; no retirement authorization.");
            return;
        }
        if (HasManualLaneDirections(node)) return;
        var sources = new RoadCommitSources<Entity>();
        foreach (var source in EntityManager.GetBuffer<ModifiedLaneConnections>(node, true)) sources.AddOriginal(source.modifiedConnections);
        commitSources[node] = sources;
        roadCommit.AuthorizeAutomatic(node, true);
        if (replacement != Entity.Null)
        {
            commitSources[replacement] = sources;
            roadCommit.AuthorizeAutomatic(replacement, true);
        }
    }

    internal void AuthorizePreviewCommitSources(Entity node, Entity preview)
    {
        if (!commitSources.TryGetValue(node, out var sources) ||
            !EntityManager.HasBuffer<ModifiedLaneConnections>(preview)) return;
        foreach (var entry in EntityManager.GetBuffer<ModifiedLaneConnections>(preview, true))
        {
            Entity child = entry.modifiedConnections;
            if (EntityManager.HasComponent<DataTemp>(child))
                sources.AuthorizeReplacement(child, EntityManager.GetComponentData<DataTemp>(child).original);
        }
    }

    private bool CommitSourcesStillAutomatic(Entity node)
    {
        if (!commitSources.TryGetValue(node, out var authorized)) return false;
        if (!EntityManager.HasBuffer<ModifiedLaneConnections>(node)) return true;
        foreach (var source in EntityManager.GetBuffer<ModifiedLaneConnections>(node, true))
        {
            if (authorized.Contains(source.modifiedConnections)) continue;
            if (EntityManager.HasComponent<DataTemp>(source.modifiedConnections) &&
                authorized.IsOriginal(EntityManager.GetComponentData<DataTemp>(source.modifiedConnections).original)) continue;
            Mod.Log.Info($"Preserved settings after road commit for {node}: source provenance is not proved automatic.");
            return false;
        }
        return true;
    }

    internal void CaptureCommittedNode(Entity node)
    {
        if (!EntityManager.Exists(node) || !EntityManager.HasComponent<Node>(node) ||
            EntityManager.HasComponent<Temp>(node) || EntityManager.HasComponent<Deleted>(node)) return;
        // A previously automatic T-junction must not retain a stale three-arm
        // preset after the next road commits a fourth arm. Only data proved
        // untouched BEFORE this exact road Apply may be retired here.
        if (roadCommit.ConsumeAutomatic(node, UnityEngine.Time.frameCount, true) &&
            !HasManualLaneDirections(node) && CommitSourcesStillAutomatic(node))
        {
            using var commands = new EntityCommandBuffer(Allocator.Temp);
            if (EntityManager.HasBuffer<ModifiedLaneConnections>(node))
                foreach (var item in EntityManager.GetBuffer<ModifiedLaneConnections>(node, true))
                    if (EntityManager.Exists(item.modifiedConnections) && !EntityManager.HasComponent<Deleted>(item.modifiedConnections))
                        commands.AddComponent<Deleted>(item.modifiedConnections);
            commands.RemoveComponent<ModifiedLaneConnections>(node);
            commands.RemoveComponent<ModifiedConnections>(node);
            commands.RemoveComponent<AutomaticSource>(node);
            commands.RemoveComponent<AutomaticJunction>(node);
            if (!EntityManager.HasComponent<Updated>(node)) commands.AddComponent<Updated>(node);
            commands.Playback(EntityManager);
            StopTrackingGeneration(node);
            Mod.Log.Info($"Retired untouched automatic preset after road commit for {node}; native topology will regenerate before balancing.");
        }
        int arms = EntityManager.HasBuffer<ConnectedEdge>(node) ? EntityManager.GetBuffer<ConnectedEdge>(node, true).Length : -1;
        if (Mod.Verbose) Mod.Log.Info($"Road Apply target {node}: arms={arms}, auto={EntityManager.HasComponent<AutomaticJunction>(node)}, overrideSources={OverrideSourceCount(node)}, protected={Protected(node)}.");
        QueueRoadChange(node);
    }
}
