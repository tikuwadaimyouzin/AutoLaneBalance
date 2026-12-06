using Game;
using Game.Common;
using Game.Net;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;

namespace AutoLaneBalance;

// Observe final, non-preview entities after lane generation and its barriers.
// Created/Updated still exist here; cleanup removes those tags later in the frame.
public partial class RoadChangeCollectorSystem : GameSystemBase
{
    private EntityQuery nodes, edges;
    protected override void OnCreate()
    {
        base.OnCreate();
        var none = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() };
        var changed = new[] { ComponentType.ReadOnly<Created>(), ComponentType.ReadOnly<Updated>() };
        nodes = GetEntityQuery(new EntityQueryDesc {
            All = new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<ConnectedEdge>() }, Any = changed, None = none
        });
        edges = GetEntityQuery(new EntityQueryDesc {
            All = new[] { ComponentType.ReadOnly<Edge>() }, Any = changed, None = none
        });
    }
    protected override void OnUpdate()
    {
        var balance = World.GetExistingSystemManaged<BalanceSystem>();
        if (balance == null || !balance.QueueEnabled) return;
        balance.VerifyGeneratedLanes();
        var directionNodes = new System.Collections.Generic.HashSet<Entity>();
        using var changedNodes = nodes.ToEntityArray(Allocator.Temp);
        foreach (var node in changedNodes) { balance.QueueRoadChange(node); directionNodes.Add(node); }
        using var changedEdges = edges.ToEntityArray(Allocator.Temp);
        foreach (var edge in changedEdges)
        {
            var value = EntityManager.GetComponentData<Edge>(edge);
            balance.QueueRoadChange(value.m_Start);
            balance.QueueRoadChange(value.m_End);
            directionNodes.Add(value.m_Start); directionNodes.Add(value.m_End);
        }
        foreach (var node in directionNodes) balance.RefreshApproachDirections(node);
        balance.ProcessGeneratedRoadChanges();
    }
}
