using Broadcast.Api.Models;
using Broadcast.Api.Security;
using Broadcast.Contracts;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;

namespace Broadcast.Api.Endpoints;

public static class RouterSnapshotEndpoints
{
    public static IEndpointRouteBuilder MapRouterSnapshotEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/devices/{deviceId}/snapshots");

        group.MapGet("", ListAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        group.MapPost("", CaptureAsync).RequireAuthorization(BroadcastPolicies.Admin);
        group.MapDelete("/{snapshotId}", DeleteAsync).RequireAuthorization(BroadcastPolicies.Admin);
        group.MapGet("/{snapshotId}/diff", DiffAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        group.MapPost("/{snapshotId}/restore", RestoreAsync).RequireAuthorization(BroadcastPolicies.Admin);

        return app;
    }

    private static async Task<IResult> ListAsync(
        string deviceId,
        IRouterSnapshotRepository repository,
        CancellationToken cancellationToken)
    {
        var items = await repository.GetByDeviceAsync(deviceId, cancellationToken).ConfigureAwait(false);
        return Results.Ok(items);
    }

    private static async Task<IResult> CaptureAsync(
        string deviceId,
        CaptureRouterSnapshotRequest request,
        IRouterSnapshotService service,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return Results.BadRequest(new { error = "Snapshot Name is required." });
        }

        try
        {
            var snapshot = await service.CaptureAsync(deviceId, request.Name, request.Description, cancellationToken)
                .ConfigureAwait(false);
            await AuditLogHelper.RecordAsync(
                    auditLogRepository, httpContext, timeProvider,
                    "ROUTER_SNAPSHOT_CAPTURE", deviceId, $"snapshot={snapshot.Id} name={snapshot.Name}",
                    succeeded: true, cancellationToken)
                .ConfigureAwait(false);
            return Results.Created($"/api/devices/{deviceId}/snapshots/{snapshot.Id}", snapshot);
        }
        catch (KeyNotFoundException ex)
        {
            return Results.NotFound(new { error = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Results.BadRequest(new { error = ex.Message });
        }
    }

    private static async Task<IResult> DiffAsync(
        string deviceId,
        string snapshotId,
        IRouterSnapshotService service,
        CancellationToken cancellationToken)
    {
        try
        {
            var diff = await service.DiffAsync(deviceId, snapshotId, cancellationToken).ConfigureAwait(false);
            return Results.Ok(diff);
        }
        catch (KeyNotFoundException ex)
        {
            return Results.NotFound(new { error = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Results.BadRequest(new { error = ex.Message });
        }
    }

    private static async Task<IResult> RestoreAsync(
        string deviceId,
        string snapshotId,
        RestoreRouterSnapshotRequest? request,
        IRouterSnapshotService service,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var scope = request?.Scope ?? RouterRestoreScope.All;
        var forceUnlock = request?.ForceUnlock ?? false;

        try
        {
            var result = await service.RestoreAsync(deviceId, snapshotId, scope, forceUnlock, cancellationToken)
                .ConfigureAwait(false);
            await AuditLogHelper.RecordAsync(
                    auditLogRepository, httpContext, timeProvider,
                    "ROUTER_SNAPSHOT_RESTORE", deviceId,
                    $"snapshot={snapshotId} scope={scope} force={forceUnlock} applied={result.AppliedCount} failed={result.FailedCount}",
                    succeeded: result.Succeeded, cancellationToken)
                .ConfigureAwait(false);
            return Results.Ok(result);
        }
        catch (KeyNotFoundException ex)
        {
            return Results.NotFound(new { error = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Results.BadRequest(new { error = ex.Message });
        }
    }

    private static async Task<IResult> DeleteAsync(
        string deviceId,
        string snapshotId,
        IRouterSnapshotRepository repository,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var existing = await repository.GetByIdAsync(snapshotId, cancellationToken).ConfigureAwait(false);
        if (existing is null || !string.Equals(existing.DeviceId, deviceId, StringComparison.Ordinal))
        {
            return Results.NotFound(new { error = $"Snapshot '{snapshotId}' was not found for device '{deviceId}'." });
        }

        await repository.DeleteAsync(snapshotId, cancellationToken).ConfigureAwait(false);
        await AuditLogHelper.RecordAsync(
                auditLogRepository, httpContext, timeProvider,
                "ROUTER_SNAPSHOT_DELETE", deviceId, $"snapshot={snapshotId}",
                succeeded: true, cancellationToken)
            .ConfigureAwait(false);

        return Results.NoContent();
    }
}
