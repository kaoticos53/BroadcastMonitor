using Broadcast.Api.Hubs;
using Broadcast.Api.Models;
using Broadcast.Api.Security;
using Broadcast.Contracts;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;
using Broadcast.Infrastructure.Lab;
using Microsoft.AspNetCore.SignalR;

namespace Broadcast.Api.Endpoints;

public static class StudioLabEndpoints
{
    public static IEndpointRouteBuilder MapStudioLabEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/lab/scenarios", ListScenariosAsync)
            .RequireAuthorization(BroadcastPolicies.Viewer);

        app.MapPost("/api/lab/scenarios/{scenarioId}/apply", ApplyScenarioAsync)
            .RequireAuthorization(BroadcastPolicies.Admin);

        app.MapPost("/api/lab/faults", InjectFaultAsync)
            .RequireAuthorization(BroadcastPolicies.Operator);

        return app;
    }

    private static bool IsEnabled(StudioLabOptions options, IHostEnvironment env) =>
        options.Enabled ?? env.IsDevelopment();

    private static async Task<IResult> ListScenariosAsync(
        StudioLabOptions options,
        IHostEnvironment env,
        IStudioLabService labService,
        CancellationToken cancellationToken)
    {
        if (!IsEnabled(options, env))
        {
            return Results.NotFound(new { error = "Studio Lab endpoints are disabled in this environment." });
        }

        var scenarios = await labService.ListScenariosAsync(cancellationToken).ConfigureAwait(false);
        return Results.Ok(scenarios);
    }

    private static async Task<IResult> ApplyScenarioAsync(
        string scenarioId,
        StudioLabOptions options,
        IHostEnvironment env,
        IStudioLabService labService,
        IHubContext<MonitoringHub> hubContext,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!IsEnabled(options, env))
        {
            return Results.NotFound(new { error = "Studio Lab endpoints are disabled in this environment." });
        }

        var result = await labService.ApplyScenarioAsync(scenarioId, cancellationToken).ConfigureAwait(false);
        if (result is null)
        {
            return Results.NotFound(new { error = $"Lab scenario '{scenarioId}' was not found." });
        }

        await AuditLogHelper.RecordAsync(
                auditLogRepository, httpContext, timeProvider,
                "LAB_APPLY", result.ScenarioId,
                $"devices={result.DevicesApplied} edges={result.EdgesApplied} salvos={result.SalvosApplied}",
                succeeded: true, cancellationToken)
            .ConfigureAwait(false);

        await hubContext.Clients.All
            .SendAsync(
                MonitoringHubEvents.TopologyUpdated,
                new TopologyUpdatedNotification(result.TopologyId, result.TopologyId, Deleted: false, result.AppliedAt),
                cancellationToken)
            .ConfigureAwait(false);

        return Results.Ok(result);
    }

    private static async Task<IResult> InjectFaultAsync(
        LabFaultRequest request,
        StudioLabOptions options,
        IHostEnvironment env,
        IStudioLabService labService,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!IsEnabled(options, env))
        {
            return Results.NotFound(new { error = "Studio Lab endpoints are disabled in this environment." });
        }

        if (string.IsNullOrWhiteSpace(request.DeviceId) || string.IsNullOrWhiteSpace(request.FaultType))
        {
            return Results.BadRequest(new { error = "DeviceId and FaultType are required." });
        }

        var result = await labService.InjectFaultAsync(request, cancellationToken).ConfigureAwait(false);

        await AuditLogHelper.RecordAsync(
                auditLogRepository, httpContext, timeProvider,
                "LAB_FAULT", request.DeviceId,
                $"fault={request.FaultType} target={result.Target}",
                succeeded: result.Succeeded, cancellationToken)
            .ConfigureAwait(false);

        if (!result.Succeeded && result.Target == "external")
        {
            return Results.Json(result, statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        return result.Succeeded ? Results.Ok(result) : Results.BadRequest(result);
    }
}
