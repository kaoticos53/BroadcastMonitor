using Broadcast.Api.Models;
using Broadcast.Api.Security;
using Broadcast.Contracts;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;

namespace Broadcast.Api.Endpoints;

public static class SalvoEndpoints
{
    public static IEndpointRouteBuilder MapSalvoEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/salvos", GetSalvosAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        api.MapPost("/salvos", CreateSalvoAsync).RequireAuthorization(BroadcastPolicies.Admin);
        api.MapPut("/salvos/{salvoId}", UpdateSalvoAsync).RequireAuthorization(BroadcastPolicies.Admin);
        api.MapDelete("/salvos/{salvoId}", DeleteSalvoAsync).RequireAuthorization(BroadcastPolicies.Admin);
        api.MapPost("/salvos/{salvoId}/execute", ExecuteSalvoAsync).RequireAuthorization(BroadcastPolicies.Operator);

        return app;
    }

    private static async Task<IResult> GetSalvosAsync(
        ISalvoRepository salvoRepository,
        CancellationToken cancellationToken)
    {
        var salvos = await salvoRepository.GetAllAsync(cancellationToken).ConfigureAwait(false);
        return Results.Ok(salvos);
    }

    private static async Task<IResult> CreateSalvoAsync(
        UpsertSalvoRequest request,
        ISalvoRepository salvoRepository,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Id))
        {
            return Results.BadRequest(new { error = "Salvo Id is required." });
        }

        var validationError = ValidateSalvoRequest(request);
        if (validationError is not null)
        {
            return Results.BadRequest(new { error = validationError });
        }

        var salvo = new RoutingSalvo(
            Id: request.Id.Trim(),
            Name: request.Name.Trim(),
            Entries: request.Entries,
            Description: string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            UpdatedAt: timeProvider.GetUtcNow());

        var saved = await salvoRepository.UpsertAsync(salvo, cancellationToken).ConfigureAwait(false);
        await AuditLogHelper.RecordAsync(
                auditLogRepository, httpContext, timeProvider,
                "SALVO_UPSERT", saved.Id, $"name={saved.Name} entries={saved.Entries.Count}",
                succeeded: true, cancellationToken)
            .ConfigureAwait(false);
        return Results.Created($"/api/salvos/{saved.Id}", saved);
    }

    private static async Task<IResult> UpdateSalvoAsync(
        string salvoId,
        UpsertSalvoRequest request,
        ISalvoRepository salvoRepository,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var validationError = ValidateSalvoRequest(request);
        if (validationError is not null)
        {
            return Results.BadRequest(new { error = validationError });
        }

        var salvo = new RoutingSalvo(
            Id: salvoId.Trim(),
            Name: request.Name.Trim(),
            Entries: request.Entries,
            Description: string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            UpdatedAt: timeProvider.GetUtcNow());

        var saved = await salvoRepository.UpsertAsync(salvo, cancellationToken).ConfigureAwait(false);
        await AuditLogHelper.RecordAsync(
                auditLogRepository, httpContext, timeProvider,
                "SALVO_UPSERT", saved.Id, $"name={saved.Name} entries={saved.Entries.Count}",
                succeeded: true, cancellationToken)
            .ConfigureAwait(false);
        return Results.Ok(saved);
    }

    private static async Task<IResult> DeleteSalvoAsync(
        string salvoId,
        ISalvoRepository salvoRepository,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var deleted = await salvoRepository.DeleteAsync(salvoId, cancellationToken).ConfigureAwait(false);
        if (deleted)
        {
            await AuditLogHelper.RecordAsync(
                    auditLogRepository, httpContext, timeProvider,
                    "SALVO_DELETE", salvoId, "Deleted salvo",
                    succeeded: true, cancellationToken)
                .ConfigureAwait(false);
            return Results.NoContent();
        }

        return Results.NotFound(new { error = $"Salvo '{salvoId}' was not found." });
    }

    private static async Task<IResult> ExecuteSalvoAsync(
        string salvoId,
        ISalvoRepository salvoRepository,
        IDeviceRegistry deviceRegistry,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var salvo = await salvoRepository.GetByIdAsync(salvoId, cancellationToken).ConfigureAwait(false);
        if (salvo is null)
        {
            return Results.NotFound(new { error = $"Salvo '{salvoId}' was not found." });
        }

        var results = new List<SalvoEntryExecutionResult>(salvo.Entries.Count);
        var succeededCount = 0;
        var failedCount = 0;

        foreach (var entry in salvo.Entries)
        {
            var level = string.IsNullOrWhiteSpace(entry.Level) ? "Video" : entry.Level;
            var driver = deviceRegistry.GetDriver(entry.DeviceId);
            if (driver is not IRouterControl routerControl)
            {
                failedCount++;
                results.Add(new SalvoEntryExecutionResult(
                    entry.DeviceId,
                    entry.DestinationIndex,
                    entry.SourceIndex,
                    level,
                    Succeeded: false,
                    Error: driver is null
                        ? $"Device '{entry.DeviceId}' is not active."
                        : $"Device '{entry.DeviceId}' does not support RouterControl."));
                continue;
            }

            try
            {
                await routerControl.TakeAsync(entry.DestinationIndex, entry.SourceIndex, level, cancellationToken)
                    .ConfigureAwait(false);
                succeededCount++;
                results.Add(new SalvoEntryExecutionResult(
                    entry.DeviceId,
                    entry.DestinationIndex,
                    entry.SourceIndex,
                    level,
                    Succeeded: true));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                failedCount++;
                results.Add(new SalvoEntryExecutionResult(
                    entry.DeviceId,
                    entry.DestinationIndex,
                    entry.SourceIndex,
                    level,
                    Succeeded: false,
                    Error: ex.Message));
            }
        }

        var executionResult = new SalvoExecutionResult(
            SalvoId: salvo.Id,
            SalvoName: salvo.Name,
            AllSucceeded: failedCount == 0,
            SucceededCount: succeededCount,
            FailedCount: failedCount,
            Results: results,
            ExecutedAt: timeProvider.GetUtcNow());

        await AuditLogHelper.RecordAsync(
                auditLogRepository, httpContext, timeProvider,
                "SALVO_EXECUTE", salvo.Id, $"succeeded={succeededCount} failed={failedCount}",
                succeeded: failedCount == 0, cancellationToken)
            .ConfigureAwait(false);

        return Results.Ok(executionResult);
    }

    private static string? ValidateSalvoRequest(UpsertSalvoRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return "Salvo Name is required.";
        }

        if (request.Entries is null || request.Entries.Count == 0)
        {
            return "Salvo must contain at least one crosspoint entry.";
        }

        foreach (var entry in request.Entries)
        {
            if (string.IsNullOrWhiteSpace(entry.DeviceId))
            {
                return "Every salvo entry must have a non-empty DeviceId.";
            }

            if (entry.DestinationIndex < 0 || entry.SourceIndex < 0)
            {
                return "Salvo entry DestinationIndex and SourceIndex must be non-negative.";
            }
        }

        return null;
    }
}
