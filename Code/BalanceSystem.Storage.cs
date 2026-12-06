using System.Collections.Generic;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Traffic.Components;
using Traffic.Components.LaneConnections;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace AutoLaneBalance;

public partial class BalanceSystem
{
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
        return HasManualLaneDirections(node) ? "manual-lane-directions" : null;
    }

    // Component presence depends on the archetype, not on mutable lane data.
    // Cache only that presence; manual connection contents are always re-read.
    private bool HasManualLaneDirections(Entity node)
    {
        var archetype = EntityManager.GetChunk(node).Archetype;
        if (manualDirectionArchetypes.TryGetValue(archetype, out bool manual)) return manual;
        using var types = EntityManager.GetComponentTypes(node, Allocator.Temp);
        foreach (var type in types)
            if (type.GetManagedType()?.Name == "CustomLaneDirection") { manual = true; break; }
        manualDirectionArchetypes.Add(archetype, manual);
        return manual;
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
        snapshotSources.Clear(); snapshotChildren.Clear();
        foreach (var live in current)
        {
            if (snapshotSources.ContainsKey(live.modifiedConnections)) return false;
            snapshotSources.Add(live.modifiedConnections, live);
        }
        foreach (var source in saved)
        {
            var a = source.Value;
            if (!snapshotChildren.Add(a.modifiedConnections) || !snapshotSources.TryGetValue(a.modifiedConnections, out var b) ||
                a.edgeEntity != b.edgeEntity || a.laneIndex != b.laneIndex ||
                !math.all(a.carriagewayAndGroup == b.carriagewayAndGroup) || !math.all(a.lanePosition == b.lanePosition)) return false;
            if (!EntityManager.HasBuffer<GeneratedConnection>(a.modifiedConnections) ||
                !EntityManager.HasBuffer<AutomaticConnection>(a.modifiedConnections)) return false;
            var connections = EntityManager.GetBuffer<GeneratedConnection>(a.modifiedConnections, true);
            var original = EntityManager.GetBuffer<AutomaticConnection>(a.modifiedConnections, true);
            if (connections.Length != original.Length) return false;
            for (int i = 0; i < connections.Length; i++)
                if (!connections[i].Equals(original[i].Value)) return false;
        }
        return true;
    }

    private void Commit(Entity node, Dictionary<Endpoint, List<GeneratedConnection>> plan)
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
        // Updated is set by ApplyGenerationRefreshes immediately BEFORE the
        // next native pass. Tags written here would be cleared by Cleanup.
        commands.Playback(EntityManager);
        TrackGeneration(node);
    }
}
