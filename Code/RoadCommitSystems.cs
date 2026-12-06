using System.Collections.Generic;
using Game;
using Game.Common;
using Game.Net;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;

namespace AutoLaneBalance;

// A road or bulldozer tool has decided Apply, before ToolOutputSystem applies it.
public partial class RoadCommitBeginSystem : GameSystemBase
{
    private EntityQuery tempNodes, tempEdges;
    private readonly HashSet<Entity> originals = new();
    protected override void OnCreate()
    {
        base.OnCreate();
        tempNodes = GetEntityQuery(ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<Temp>(), ComponentType.Exclude<Deleted>());
        tempEdges = GetEntityQuery(ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Temp>(), ComponentType.Exclude<Deleted>());
    }
    protected override void OnUpdate()
    {
        var balance = World.GetExistingSystemManaged<BalanceSystem>();
        if (balance == null) return;
        var tools = World.GetOrCreateSystemManaged<ToolSystem>();
        bool apply = balance.QueueEnabled && RoadUpdatePolicy.CanCaptureCommit(
            tools.activeTool is NetToolSystem, tools.activeTool is BulldozeToolSystem, tools.applyMode == ApplyMode.Apply);
        balance.BeginRoadCommit(UnityEngine.Time.frameCount, apply);
        if (!apply) return;
        // Splitting/replacing a road can change an existing junction even if
        // no surviving preview node names that junction as m_Original. Capture
        // both ORIGINAL edge endpoints before Traffic remaps their settings.
        originals.Clear();
        using var roads = tempEdges.ToEntityArray(Allocator.Temp);
        foreach (var entity in roads)
        {
            var temp = EntityManager.GetComponentData<Temp>(entity);
            if ((temp.m_Flags & TempFlags.Cancel) != 0 || !EntityManager.HasComponent<Edge>(temp.m_Original)) continue;
            var edge = EntityManager.GetComponentData<Edge>(temp.m_Original);
            originals.Add(edge.m_Start); originals.Add(edge.m_End);
        }
        foreach (var node in originals) balance.AuthorizeAutomaticRoadCommit(node, Entity.Null);

        using var entities = tempNodes.ToEntityArray(Allocator.Temp);
        foreach (var entity in entities)
        {
            var temp = EntityManager.GetComponentData<Temp>(entity);
            if (temp.m_Original == Entity.Null || (temp.m_Flags & TempFlags.Cancel) != 0) continue;
            balance.AuthorizeAutomaticRoadCommit(temp.m_Original, (temp.m_Flags & TempFlags.Replace) != 0 ? entity : Entity.Null);
            // Record identity BEFORE ApplyLaneConnectionsSystem removes DataTemp.
            balance.AuthorizePreviewCommitSources(temp.m_Original, entity);
        }
    }
}

// ApplyNetSystem writes Applied to real nodes/edges through ToolOutputBarrier.
// Read AFTER playback, before the normal MainLoop modification pass.
public partial class RoadCommitCaptureSystem : GameSystemBase
{
    private EntityQuery nodes, edges;
    private readonly HashSet<Entity> targets = new();
    protected override void OnCreate()
    {
        base.OnCreate();
        var none = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() };
        nodes = GetEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<Applied>() }, None = none });
        edges = GetEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Applied>() }, None = none });
    }
    protected override void OnUpdate()
    {
        var balance = World.GetExistingSystemManaged<BalanceSystem>();
        if (balance == null || !balance.QueueEnabled || !balance.IsRoadCommit(UnityEngine.Time.frameCount)) return;
        using var appliedNodes = nodes.ToEntityArray(Allocator.Temp);
        using var appliedEdges = edges.ToEntityArray(Allocator.Temp);
        targets.Clear();
        foreach (var node in appliedNodes) targets.Add(node);
        foreach (var entity in appliedEdges)
        {
            var edge = EntityManager.GetComponentData<Edge>(entity);
            targets.Add(edge.m_Start); targets.Add(edge.m_End);
        }
        foreach (var node in targets) balance.CaptureCommittedNode(node);
        if (Mod.Verbose) Mod.Log.Info($"Captured road Apply after ToolOutputBarrier: nodes={appliedNodes.Length}, edges={appliedEdges.Length}, targets={targets.Count}, frame={UnityEngine.Time.frameCount}, tool={World.GetOrCreateSystemManaged<ToolSystem>().activeTool?.GetType().Name}.");
    }
}
