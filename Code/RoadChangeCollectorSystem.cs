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
    private BalanceSystem balance;
    private readonly System.Collections.Generic.HashSet<Entity> changedJunctions = new();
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
        changedJunctions.Clear();
        balance ??= World.GetExistingSystemManaged<BalanceSystem>();
        if (balance == null || !balance.QueueEnabled) return;
        balance.VerifyGeneratedLanes();
        if (!nodes.IsEmptyIgnoreFilter)
        {
            using var changedNodes = nodes.ToEntityArray(Allocator.Temp);
            foreach (var node in changedNodes) changedJunctions.Add(node);
        }
        if (!edges.IsEmptyIgnoreFilter)
        {
            using var changedEdges = edges.ToEntityArray(Allocator.Temp);
            foreach (var edge in changedEdges)
            {
                var value = EntityManager.GetComponentData<Edge>(edge);
                changedJunctions.Add(value.m_Start); changedJunctions.Add(value.m_End);
            }
        }
        // A node and all its adjoining edges produce the same event. Check
        // protection once per junction, rather than once per reported entity.
        foreach (var node in changedJunctions)
        {
            balance.QueueRoadChange(node);
            balance.RefreshApproachDirections(node);
        }
        balance.ProcessGeneratedRoadChanges();
    }
}
