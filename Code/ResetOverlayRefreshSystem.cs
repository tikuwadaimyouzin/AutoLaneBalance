using System.Collections.Generic;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Tools;
using Traffic.CommonData;
using Traffic.Components;
using Traffic.Components.LaneConnections;
using Traffic.Tools;
using Unity.Collections;
using Unity.Entities;

namespace AutoLaneBalance;

// Runs after TrafficLaneSystem's lane generation and before Traffic rebuilds
// the edit overlay. Keep connectors and selection; replace only connection views.
public partial class ResetOverlayRefreshSystem : GameSystemBase
{
    private EntityQuery helpers;
    protected override void OnCreate()
    {
        base.OnCreate();
        helpers = GetEntityQuery(ComponentType.ReadOnly<EditIntersection>(), ComponentType.ReadOnly<EditLaneConnections>(),
            ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Temp>());
    }

    protected override void OnUpdate()
    {
        var balance = World.GetExistingSystemManaged<BalanceSystem>();
        if (balance == null || balance.OverlayRefresh == Entity.Null) return;
        Entity node = balance.OverlayRefresh;
        balance.OverlayRefresh = Entity.Null;
        if (Mod.Settings == null || !Mod.Settings.Enabled ||
            !(World.GetOrCreateSystemManaged<ToolSystem>().activeTool is LaneConnectorToolSystem tool) || tool.SelectedNode != node) return;
        // This is an explicit reset-only structural operation, once per reset.
        EntityManager.CompleteAllTrackedJobs();
        using var entities = helpers.ToEntityArray(Allocator.Temp);
        var obsolete = new HashSet<Entity>();
        int refreshed = 0;
        foreach (var helper in entities)
        {
            if (EntityManager.GetComponentData<EditIntersection>(helper).node != node) continue;
            if (EntityManager.HasBuffer<ConnectorElement>(helper))
                foreach (var connector in EntityManager.GetBuffer<ConnectorElement>(helper, true))
                {
                    if (!EntityManager.HasBuffer<Traffic.Components.LaneConnections.LaneConnection>(connector.entity)) continue;
                    var connections = EntityManager.GetBuffer<Traffic.Components.LaneConnections.LaneConnection>(connector.entity);
                    foreach (var connection in connections) obsolete.Add(connection.connection);
                    connections.Clear();
                }
            if (!EntityManager.HasComponent<Updated>(helper)) EntityManager.AddComponent<Updated>(helper);
            refreshed++;
        }
        foreach (var entity in obsolete)
            if (EntityManager.Exists(entity) && EntityManager.HasBuffer<Traffic.Components.LaneConnections.Connection>(entity))
                EntityManager.DestroyEntity(entity);
        Mod.Log.Info($"Refreshed Traffic reset overlay for {node}: helpers={refreshed}. Selection retained.");
    }
}
