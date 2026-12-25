using System.Text.RegularExpressions;
using Broadcast.Api.Hubs;
using Broadcast.Api.Models;
using Broadcast.Api.Security;
using Broadcast.Contracts;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;
using Microsoft.AspNetCore.SignalR;

namespace Broadcast.Api.Endpoints;

public static class TopologyEndpoints
{
    internal static readonly Regex TopologySlugRegex = new("^[a-zA-Z0-9_-]{1,64}$", RegexOptions.Compiled);

    public static IEndpointRouteBuilder MapTopologyEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/topology", GetTopologyAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        api.MapPut("/topology", SaveTopologyAsync).RequireAuthorization(BroadcastPolicies.Admin);
        api.MapGet("/topology/drc", GetTopologyDrcAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        api.MapGet("/topologies", ListTopologiesAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        api.MapGet("/topologies/{topologyId}", GetTopologyByIdAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        api.MapGet("/topologies/{topologyId}/hierarchy", GetTopologyHierarchyAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        api.MapPut("/topologies/{topologyId}", SaveTopologyByIdAsync).RequireAuthorization(BroadcastPolicies.Admin);
        api.MapDelete("/topologies/{topologyId}", DeleteTopologyByIdAsync).RequireAuthorization(BroadcastPolicies.Admin);

        return app;
    }

    private static async Task<IResult> GetTopologyAsync(
        ITopologyRepository topologyRepository,
        CancellationToken cancellationToken)
    {
        var layout = await topologyRepository.GetAsync(cancellationToken).ConfigureAwait(false);
        return Results.Ok(layout);
    }

    private static Task<IResult> SaveTopologyAsync(
        SaveTopologyRequest request,
        ITopologyRepository topologyRepository,
        IHubContext<MonitoringHub> hubContext,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken) =>
        SaveTopologyCoreAsync(
            "default",
            request,
            topologyRepository,
            hubContext,
            auditLogRepository,
            httpContext,
            timeProvider,
            cancellationToken);

    private static async Task<IResult> ListTopologiesAsync(
        ITopologyRepository topologyRepository,
        CancellationToken cancellationToken)
    {
        var summaries = await topologyRepository.ListAsync(cancellationToken).ConfigureAwait(false);
        return Results.Ok(summaries);
    }

    private static async Task<IResult> GetTopologyByIdAsync(
        string topologyId,
        ITopologyRepository topologyRepository,
        CancellationToken cancellationToken)
    {
        if (!TopologySlugRegex.IsMatch(topologyId))
        {
            return Results.BadRequest(new { error = "Topology id must match ^[a-zA-Z0-9_-]{1,64}$." });
        }

        if (string.Equals(topologyId, "default", StringComparison.Ordinal))
        {
            var defaultLayout = await topologyRepository.GetAsync(cancellationToken).ConfigureAwait(false);
            return Results.Ok(defaultLayout);
        }

        var layout = await topologyRepository.GetByIdAsync(topologyId, cancellationToken).ConfigureAwait(false);
        return layout is null
            ? Results.NotFound(new { error = $"Topology '{topologyId}' was not found." })
            : Results.Ok(layout);
    }

    private static async Task<IResult> GetTopologyHierarchyAsync(
        string topologyId,
        ITopologyRepository topologyRepository,
        CancellationToken cancellationToken)
    {
        if (!TopologySlugRegex.IsMatch(topologyId))
        {
            return Results.BadRequest(new { error = "Topology id must match ^[a-zA-Z0-9_-]{1,64}$." });
        }

        var layout = string.Equals(topologyId, "default", StringComparison.Ordinal)
            ? await topologyRepository.GetAsync(cancellationToken).ConfigureAwait(false)
            : await topologyRepository.GetByIdAsync(topologyId, cancellationToken).ConfigureAwait(false);

        if (layout is null)
        {
            return Results.NotFound(new { error = $"Topology '{topologyId}' was not found." });
        }

        var summaries = await topologyRepository.ListAsync(cancellationToken).ConfigureAwait(false);
        var breadcrumbs = TopologyHierarchy.BuildBreadcrumbs(layout.Id, summaries);
        var children = summaries
            .Where(s => string.Equals(s.ParentTopologyId, layout.Id, StringComparison.Ordinal))
            .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var childLayoutsById = new Dictionary<string, TopologyLayout>(StringComparer.Ordinal);
        foreach (var node in layout.Nodes)
        {
            if (node.Kind == TopologyNodeKind.Subsystem &&
                !string.IsNullOrWhiteSpace(node.ChildTopologyId) &&
                !childLayoutsById.ContainsKey(node.ChildTopologyId))
            {
                var child = await topologyRepository.GetByIdAsync(node.ChildTopologyId, cancellationToken)
                    .ConfigureAwait(false);
                if (child is not null)
                {
                    childLayoutsById[node.ChildTopologyId] = child;
                }
            }
        }

        var mismatches = TopologyHierarchy.ValidateBoundaries(layout, childLayoutsById);
        return Results.Ok(new TopologyHierarchyReport(layout.Id, breadcrumbs, children, mismatches));
    }

    private static Task<IResult> SaveTopologyByIdAsync(
        string topologyId,
        SaveTopologyRequest request,
        ITopologyRepository topologyRepository,
        IHubContext<MonitoringHub> hubContext,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        bool syncParent = false,
        CancellationToken cancellationToken = default) =>
        SaveTopologyCoreAsync(
            topologyId,
            request,
            topologyRepository,
            hubContext,
            auditLogRepository,
            httpContext,
            timeProvider,
            cancellationToken,
            syncParent);

    private static async Task<IResult> SaveTopologyCoreAsync(
        string topologyId,
        SaveTopologyRequest request,
        ITopologyRepository topologyRepository,
        IHubContext<MonitoringHub> hubContext,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken,
        bool syncParent = false)
    {
        if (!TopologySlugRegex.IsMatch(topologyId))
        {
            return Results.BadRequest(new { error = "Topology id must match ^[a-zA-Z0-9_-]{1,64}$." });
        }

        var nodes = request.Nodes ?? [];
        var edges = request.Edges ?? [];
        var seenNodeIds = new HashSet<string>(StringComparer.Ordinal);

        foreach (var node in nodes)
        {
            if (string.IsNullOrWhiteSpace(node.DeviceId))
            {
                return Results.BadRequest(new { error = "Every topology node must have a non-empty DeviceId." });
            }

            if (!seenNodeIds.Add(node.DeviceId))
            {
                return Results.BadRequest(new { error = $"Duplicate topology node DeviceId '{node.DeviceId}'." });
            }

            if (!double.IsFinite(node.X) || !double.IsFinite(node.Y))
            {
                return Results.BadRequest(new { error = $"Topology node '{node.DeviceId}' has non-finite coordinates." });
            }

            if (!string.IsNullOrWhiteSpace(node.ChildTopologyId) && !TopologySlugRegex.IsMatch(node.ChildTopologyId.Trim()))
            {
                return Results.BadRequest(new { error = $"Topology node '{node.DeviceId}' has invalid ChildTopologyId '{node.ChildTopologyId}'." });
            }
        }

        string? normalizedParentId = null;
        if (!string.IsNullOrWhiteSpace(request.ParentTopologyId))
        {
            normalizedParentId = request.ParentTopologyId.Trim();
            if (!TopologySlugRegex.IsMatch(normalizedParentId))
            {
                return Results.BadRequest(new { error = "ParentTopologyId must match ^[a-zA-Z0-9_-]{1,64}$." });
            }

            var existingSummaries = await topologyRepository.ListAsync(cancellationToken).ConfigureAwait(false);
            if (TopologyHierarchy.WouldCreateCycle(topologyId, normalizedParentId, existingSummaries))
            {
                return Results.BadRequest(new { error = $"Setting ParentTopologyId to '{normalizedParentId}' would create a hierarchy cycle." });
            }
        }

        foreach (var edge in edges)
        {
            if (string.IsNullOrWhiteSpace(edge.Id) ||
                string.IsNullOrWhiteSpace(edge.SourceDeviceId) ||
                string.IsNullOrWhiteSpace(edge.TargetDeviceId))
            {
                return Results.BadRequest(new { error = "Every topology edge must have non-empty Id, SourceDeviceId, and TargetDeviceId." });
            }

            if (edge.SourcePortIndex is < 0 || edge.TargetPortIndex is < 0)
            {
                return Results.BadRequest(new { error = $"Topology edge '{edge.Id}' has negative port index." });
            }
        }

        var resolvedName = string.IsNullOrWhiteSpace(request.Name)
            ? (string.Equals(topologyId, "default", StringComparison.Ordinal) ? "Default" : topologyId)
            : request.Name.Trim();

        var saved = await topologyRepository.SaveAsync(
                topologyId,
                new TopologyLayout(nodes, edges, timeProvider.GetUtcNow(), topologyId, resolvedName, request.Description, normalizedParentId, request.ViewLevel),
                cancellationToken)
            .ConfigureAwait(false);

        await AuditLogHelper.RecordAsync(
                auditLogRepository, httpContext, timeProvider,
                "TOPOLOGY_SAVE", topologyId, $"name={saved.Name} nodes={nodes.Count} edges={edges.Count}",
                succeeded: true, cancellationToken)
            .ConfigureAwait(false);

        await hubContext.Clients.All
            .SendAsync(
                MonitoringHubEvents.TopologyUpdated,
                new TopologyUpdatedNotification(saved.Id, saved.Name, Deleted: false, saved.UpdatedAt),
                cancellationToken)
            .ConfigureAwait(false);

        if (syncParent && !string.IsNullOrWhiteSpace(saved.ParentTopologyId))
        {
            var parentLayout = string.Equals(saved.ParentTopologyId, "default", StringComparison.Ordinal)
                ? await topologyRepository.GetAsync(cancellationToken).ConfigureAwait(false)
                : await topologyRepository.GetByIdAsync(saved.ParentTopologyId, cancellationToken).ConfigureAwait(false);

            if (parentLayout is not null)
            {
                var syncedParent = TopologyHierarchy.SyncParentForChild(parentLayout, saved) with
                {
                    UpdatedAt = timeProvider.GetUtcNow()
                };
                var savedParent = await topologyRepository
                    .SaveAsync(parentLayout.Id, syncedParent, cancellationToken)
                    .ConfigureAwait(false);

                await hubContext.Clients.All
                    .SendAsync(
                        MonitoringHubEvents.TopologyUpdated,
                        new TopologyUpdatedNotification(savedParent.Id, savedParent.Name, Deleted: false, savedParent.UpdatedAt),
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        return Results.Ok(saved);
    }

    private static async Task<IResult> DeleteTopologyByIdAsync(
        string topologyId,
        ITopologyRepository topologyRepository,
        IHubContext<MonitoringHub> hubContext,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TopologySlugRegex.IsMatch(topologyId))
        {
            return Results.BadRequest(new { error = "Topology id must match ^[a-zA-Z0-9_-]{1,64}$." });
        }

        if (string.Equals(topologyId, "default", StringComparison.Ordinal))
        {
            return Results.BadRequest(new { error = "The 'default' topology cannot be deleted." });
        }

        var deleted = await topologyRepository.DeleteAsync(topologyId, cancellationToken).ConfigureAwait(false);
        if (!deleted)
        {
            return Results.NotFound(new { error = $"Topology '{topologyId}' was not found." });
        }

        var now = timeProvider.GetUtcNow();
        await AuditLogHelper.RecordAsync(
                auditLogRepository, httpContext, timeProvider,
                "TOPOLOGY_DELETE", topologyId, "Deleted topology",
                succeeded: true, cancellationToken)
            .ConfigureAwait(false);

        await hubContext.Clients.All
            .SendAsync(
                MonitoringHubEvents.TopologyUpdated,
                new TopologyUpdatedNotification(topologyId, topologyId, Deleted: true, now),
                cancellationToken)
            .ConfigureAwait(false);

        return Results.NoContent();
    }

    private static async Task<IResult> GetTopologyDrcAsync(
        ITopologyRepository topologyRepository,
        IDeviceConfigurationRepository deviceConfigurationRepository,
        IDeviceCatalogProvider deviceCatalogProvider,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var summaries = await topologyRepository.ListAsync(cancellationToken).ConfigureAwait(false);
        var layouts = new List<TopologyLayout>(summaries.Count + 1);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        var defaultLayout = await topologyRepository.GetAsync(cancellationToken).ConfigureAwait(false);
        layouts.Add(defaultLayout);
        seen.Add(defaultLayout.Id ?? "default");

        foreach (var summary in summaries)
        {
            if (!seen.Add(summary.Id)) continue;
            var layout = await topologyRepository.GetByIdAsync(summary.Id, cancellationToken).ConfigureAwait(false);
            if (layout is not null)
            {
                layouts.Add(layout);
            }
        }

        var configs = await deviceConfigurationRepository.GetAllAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        var catalog = await deviceCatalogProvider.GetAllAsync(cancellationToken).ConfigureAwait(false);
        var catalogById = catalog.ToDictionary(b => b.Id, StringComparer.OrdinalIgnoreCase);
        var blueprintsByDevice = new Dictionary<string, DeviceBlueprint>(StringComparer.Ordinal);
        foreach (var cfg in configs)
        {
            if (!string.IsNullOrWhiteSpace(cfg.BlueprintId) &&
                catalogById.TryGetValue(cfg.BlueprintId, out var bp))
            {
                blueprintsByDevice[cfg.Id] = bp;
            }
        }

        var report = TopologyDrcAnalyzer.Analyze(layouts, blueprintsByDevice, timeProvider.GetUtcNow());
        return Results.Ok(report);
    }
}
