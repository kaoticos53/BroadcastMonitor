using System.Text.RegularExpressions;
using Broadcast.Api.Models;
using Broadcast.Api.Security;
using Broadcast.Contracts;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;

namespace Broadcast.Api.Endpoints;

public static class CatalogEndpoints
{
    private static readonly Regex BlueprintSlugRegex = new("^[a-zA-Z0-9_-]{1,64}$", RegexOptions.Compiled);

    public static IEndpointRouteBuilder MapCatalogEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/catalog", GetCatalogAsync)
            .RequireAuthorization(BroadcastPolicies.Viewer);

        app.MapGet("/api/catalog/{blueprintId}", GetCatalogByIdAsync)
            .RequireAuthorization(BroadcastPolicies.Viewer);

        app.MapPut("/api/catalog/{blueprintId}", SaveCatalogBlueprintAsync)
            .RequireAuthorization(BroadcastPolicies.Admin);

        app.MapDelete("/api/catalog/{blueprintId}", DeleteCatalogBlueprintAsync)
            .RequireAuthorization(BroadcastPolicies.Admin);

        app.MapPost("/api/topology/validate-link", ValidateLinkAsync)
            .RequireAuthorization(BroadcastPolicies.Viewer);

        return app;
    }

    private static async Task<IResult> GetCatalogAsync(
        IDeviceCatalogProvider catalogProvider,
        CancellationToken cancellationToken)
    {
        var blueprints = await catalogProvider.GetAllAsync(cancellationToken).ConfigureAwait(false);
        return Results.Ok(blueprints);
    }

    private static async Task<IResult> GetCatalogByIdAsync(
        string blueprintId,
        IDeviceCatalogProvider catalogProvider,
        CancellationToken cancellationToken)
    {
        if (!BlueprintSlugRegex.IsMatch(blueprintId))
        {
            return Results.BadRequest(new { error = "Blueprint id must match ^[a-zA-Z0-9_-]{1,64}$." });
        }

        var blueprint = await catalogProvider.GetByIdAsync(blueprintId, cancellationToken).ConfigureAwait(false);
        return blueprint is null
            ? Results.NotFound(new { error = $"Blueprint '{blueprintId}' was not found." })
            : Results.Ok(blueprint);
    }

    private static async Task<IResult> SaveCatalogBlueprintAsync(
        string blueprintId,
        DeviceBlueprint blueprint,
        IDeviceCatalogProvider catalogProvider,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!BlueprintSlugRegex.IsMatch(blueprintId))
        {
            return Results.BadRequest(new { error = "Blueprint id must match ^[a-zA-Z0-9_-]{1,64}$." });
        }

        if (string.IsNullOrWhiteSpace(blueprint.Name) ||
            string.IsNullOrWhiteSpace(blueprint.DriverType) ||
            string.IsNullOrWhiteSpace(blueprint.ControlProtocol))
        {
            return Results.BadRequest(new { error = "Name, DriverType and ControlProtocol are required." });
        }

        var normalized = blueprint with { Id = blueprintId };
        try
        {
            var saved = await catalogProvider.SaveAsync(normalized, cancellationToken).ConfigureAwait(false);
            await AuditLogHelper.RecordAsync(
                    auditLogRepository,
                    httpContext,
                    timeProvider,
                    "CATALOG_SAVE",
                    blueprintId,
                    $"Saved device blueprint '{saved.Name}' ({saved.DriverType})",
                    succeeded: true,
                    cancellationToken)
                .ConfigureAwait(false);
            return Results.Ok(saved);
        }
        catch (InvalidDataException ex)
        {
            return Results.BadRequest(new { error = ex.Message });
        }
    }

    private static async Task<IResult> DeleteCatalogBlueprintAsync(
        string blueprintId,
        IDeviceCatalogProvider catalogProvider,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!BlueprintSlugRegex.IsMatch(blueprintId))
        {
            return Results.BadRequest(new { error = "Blueprint id must match ^[a-zA-Z0-9_-]{1,64}$." });
        }

        var deleted = await catalogProvider.DeleteAsync(blueprintId, cancellationToken).ConfigureAwait(false);
        if (!deleted)
        {
            return Results.NotFound(new { error = $"Blueprint '{blueprintId}' was not found." });
        }

        await AuditLogHelper.RecordAsync(
                auditLogRepository,
                httpContext,
                timeProvider,
                "CATALOG_DELETE",
                blueprintId,
                $"Deleted device blueprint '{blueprintId}'",
                succeeded: true,
                cancellationToken)
            .ConfigureAwait(false);

        return Results.NoContent();
    }

    private static async Task<IResult> ValidateLinkAsync(
        ValidateTopologyLinkRequest request,
        IDeviceCatalogProvider catalogProvider,
        CancellationToken cancellationToken)
    {
        var sourceMedia = request.SourceMediaType;
        PortBlueprint? sourcePort = null;

        if (!sourceMedia.HasValue && !string.IsNullOrWhiteSpace(request.SourceBlueprintId))
        {
            var sourceBp = await catalogProvider.GetByIdAsync(request.SourceBlueprintId, cancellationToken)
                .ConfigureAwait(false);
            if (sourceBp?.Ports is not null && request.SourcePortIndex.HasValue)
            {
                sourcePort = sourceBp.Ports.FirstOrDefault(p =>
                    p.Direction == RouterPortDirection.Output && p.Index == request.SourcePortIndex.Value);
            }
        }

        var targetMedia = request.TargetMediaType;
        PortBlueprint? targetPort = null;

        if (!targetMedia.HasValue && !string.IsNullOrWhiteSpace(request.TargetBlueprintId))
        {
            var targetBp = await catalogProvider.GetByIdAsync(request.TargetBlueprintId, cancellationToken)
                .ConfigureAwait(false);
            if (targetBp?.Ports is not null && request.TargetPortIndex.HasValue)
            {
                targetPort = targetBp.Ports.FirstOrDefault(p =>
                    p.Direction == RouterPortDirection.Input && p.Index == request.TargetPortIndex.Value);
            }
        }

        var result = !sourceMedia.HasValue && !targetMedia.HasValue && (sourcePort is not null || targetPort is not null)
            ? PortCompatibilityValidator.Validate(sourcePort, targetPort)
            : PortCompatibilityValidator.ValidateMedia(
                sourceMedia ?? sourcePort?.MediaType ?? PortMediaType.Generic,
                targetMedia ?? targetPort?.MediaType ?? PortMediaType.Generic);
        return Results.Ok(result);
    }
}
