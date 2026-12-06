using System.Collections.Generic;
using Game.Common;
using Game.Net;
using Game.Pathfind;
using Edge = Game.Net.Edge;
using Unity.Collections;
using Unity.Entities;

namespace AutoLaneBalance;

public partial class BalanceSystem
{
    private readonly Dictionary<(Entity, int), CarLaneFlags> approachDirections = new();
    private readonly HashSet<Entity> approachEdges = new();

    // The native direction collector skips Unsafe paths but not Forbidden
    // ones. Derive approach directions from the permitted real node paths.
    internal void RefreshApproachDirections(Entity node)
    {
        if (!QueueEnabled || !CanVerifyGeneration(node)) return;
        var edges = EntityManager.GetBuffer<ConnectedEdge>(node, true);
        var directions = approachDirections;
        directions.Clear();
        foreach (var sub in EntityManager.GetBuffer<SubLane>(node, true))
        {
            Entity entity = sub.m_SubLane;
            if ((sub.m_PathMethods & PathMethod.Road) == 0 || EntityManager.HasComponent<MasterLane>(entity) ||
                !EntityManager.HasComponent<CarLane>(entity) || !EntityManager.HasComponent<Lane>(entity)) continue;
            var car = EntityManager.GetComponentData<CarLane>(entity);
            if (!ApproachDirectionPolicy.Include(car.m_Flags)) continue;
            var lane = EntityManager.GetComponentData<Lane>(entity);
            var key = (Traffic.Systems.Helpers.NetUtils.FindEdge(edges, lane.m_StartNode), lane.m_StartNode.GetLaneIndex() & 0xff);
            directions.TryGetValue(key, out var flags);
            directions[key] = flags | (car.m_Flags & ApproachDirectionPolicy.Mask);
        }
        using var commands = new EntityCommandBuffer(Allocator.Temp);
        var changedEdges = approachEdges;
        changedEdges.Clear();
        int changed = 0;
        foreach (var road in edges)
        {
            if (!EntityManager.HasComponent<Edge>(road.m_Edge) || !EntityManager.HasBuffer<SubLane>(road.m_Edge)) continue;
            var edge = EntityManager.GetComponentData<Edge>(road.m_Edge);
            float endpoint = edge.m_End == node ? 1f : 0f;
            foreach (var sub in EntityManager.GetBuffer<SubLane>(road.m_Edge, true))
            {
                Entity entity = sub.m_SubLane;
                if (EntityManager.HasComponent<MasterLane>(entity) || EntityManager.HasComponent<SecondaryLane>(entity) ||
                    !EntityManager.HasComponent<EdgeLane>(entity) || !EntityManager.HasComponent<CarLane>(entity) ||
                    !EntityManager.HasComponent<Lane>(entity)) continue;
                var delta = EntityManager.GetComponentData<EdgeLane>(entity).m_EdgeDelta;
                if (delta.y != endpoint || delta.x == endpoint) continue;
                int index = EntityManager.GetComponentData<Lane>(entity).m_EndNode.GetLaneIndex() & 0xff;
                if (!directions.TryGetValue((road.m_Edge,index), out var actual)) continue;
                var car = EntityManager.GetComponentData<CarLane>(entity);
                var flags = ApproachDirectionPolicy.Replace(car.m_Flags, actual);
                if (flags == car.m_Flags) continue;
                car.m_Flags = flags;
                EntityManager.SetComponentData(entity, car);
                changedEdges.Add(road.m_Edge);
                changed++;
            }
        }
        foreach (var edge in changedEdges)
            if (!EntityManager.HasComponent<BatchesUpdated>(edge)) commands.AddComponent<BatchesUpdated>(edge);
        commands.Playback(EntityManager);
        if (changed != 0 && Mod.Verbose) Mod.Log.Info($"Synchronized approach directions for {node}: lanes={changed}; forbidden/unsafe paths excluded.");
    }
}
