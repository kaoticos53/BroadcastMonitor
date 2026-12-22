using Broadcast.Api.Security;
using Broadcast.Contracts;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;

namespace Broadcast.Api.Endpoints;

public static class TieLineRoutingEndpoints
{
    public static IEndpointRouteBuilder MapTieLineRoutingEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/routing/tieline");

        group.MapPost("/plan", PlanAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        group.MapPost("/execute", ExecuteAsync).RequireAuthorization(BroadcastPolicies.Operator);

        return app;
    }

    private static async Task<IResult> PlanAsync(
        TieLineRouteRequest request,
        ITieLineRoutingService service,
        CancellationToken cancellationToken)
    {
        var error = ValidateRequest(request);
        if (error is not null)
        {
            return Results.BadRequest(new { error });
        }

        var plan = await service.PlanRouteAsync(request, cancellationToken).ConfigureAwait(false);
        return Results.Ok(plan);
    }

    private static async Task<IResult> ExecuteAsync(
        TieLineRouteRequest request,
        ITieLineRoutingService service,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var error = ValidateRequest(request);
        if (error is not null)
        {
            return Results.BadRequest(new { error });
        }

        var result = await service.ExecuteRouteAsync(request, cancellationToken).ConfigureAwait(false);
        await AuditLogHelper.RecordAsync(
                auditLogRepository, httpContext, timeProvider,
                "TIELINE_ROUTE_EXECUTE",
                $"{request.SourceDeviceId}:{request.SourcePortIndex}->{request.TargetDeviceId}:{request.TargetPortIndex}",
                $"topo={request.TopologyId} level={request.Level} ok={result.AllSucceeded} rolledBack={result.RolledBack}",
                succeeded: result.AllSucceeded, cancellationToken)
            .ConfigureAwait(false);

        return result.AllSucceeded
            ? Results.Ok(result)
            : Results.Conflict(result);
    }

    private static string? ValidateRequest(TieLineRouteRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.SourceDeviceId) || string.IsNullOrWhiteSpace(request.TargetDeviceId))
        {
            return "SourceDeviceId and TargetDeviceId are required.";
        }

        if (request.SourcePortIndex < 0 || request.TargetPortIndex < 0)
        {
            return "SourcePortIndex and TargetPortIndex must be non-negative.";
        }

        return null;
    }
}
