using System.Text.RegularExpressions;
using Broadcast.Api.Models;
using Broadcast.Api.Security;
using Broadcast.Contracts;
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

        var resolvedSourceMedia = sourceMedia ?? sourcePort?.MediaType ?? PortMediaType.Generic;
        var resolvedTargetMedia = targetMedia ?? targetPort?.MediaType ?? PortMediaType.Generic;

        var result = PortCompatibilityValidator.ValidateMedia(resolvedSourceMedia, resolvedTargetMedia);
        return Results.Ok(result);
    }
}
