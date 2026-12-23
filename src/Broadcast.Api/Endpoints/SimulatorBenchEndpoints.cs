using System.Text.Json;
using Broadcast.Api.Security;
using Broadcast.Contracts;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;

namespace Broadcast.Api.Endpoints;

public static class SimulatorBenchEndpoints
{
    public static IEndpointRouteBuilder MapSimulatorBenchEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/simulators");

        group.MapGet("", GetStatusAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        group.MapGet("/{deviceId}/wire-log", GetWireLogAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        group.MapDelete("/{deviceId}/wire-log", ClearWireLogAsync).RequireAuthorization(BroadcastPolicies.Operator);
        group.MapGet("/{deviceId}/state", GetStateAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        group.MapPost("/{deviceId}/action", ExecuteActionAsync).RequireAuthorization(BroadcastPolicies.Operator);
        group.MapPost("/{deviceId}/faults", ApplyFaultAsync).RequireAuthorization(BroadcastPolicies.Operator);

        return app;
    }

    private static async Task<IResult> GetStatusAsync(
        ISimulatorDaemonClient daemonClient,
        CancellationToken cancellationToken)
    {
        var status = await daemonClient.GetStatusAsync(cancellationToken).ConfigureAwait(false);
        return Results.Ok(status);
    }

    private static async Task<IResult> GetWireLogAsync(
        string deviceId,
        long? sinceSeq,
        int? limit,
        ISimulatorDaemonClient daemonClient,
        CancellationToken cancellationToken)
    {
        var page = await daemonClient
            .GetWireLogAsync(deviceId, sinceSeq ?? 0, limit ?? 100, cancellationToken)
            .ConfigureAwait(false);

        return page is null
            ? Results.NotFound(new { error = $"Simulator instance '{deviceId}' was not found or daemon is offline." })
            : Results.Ok(page);
    }

    private static async Task<IResult> ClearWireLogAsync(
        string deviceId,
        ISimulatorDaemonClient daemonClient,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var result = await daemonClient.ClearWireLogAsync(deviceId, cancellationToken).ConfigureAwait(false);
        if (result.DaemonOffline)
        {
            return Results.Json(new { error = result.Message ?? "Simulator daemon is offline." }, statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        if (result.NotFound)
        {
            return Results.NotFound(new { error = result.Message ?? $"Simulator instance '{deviceId}' not found." });
        }

        if (!result.Ok)
        {
            return Results.BadRequest(new { error = result.Message });
        }

        await AuditLogHelper.RecordAsync(
                auditLogRepository, httpContext, timeProvider,
                "SIM_WIRELOG_CLEAR", deviceId, "Cleared simulator wire log",
                succeeded: true, cancellationToken)
            .ConfigureAwait(false);

        return Results.NoContent();
    }

    private static async Task<IResult> GetStateAsync(
        string deviceId,
        ISimulatorDaemonClient daemonClient,
        CancellationToken cancellationToken)
    {
        var json = await daemonClient.GetStateJsonAsync(deviceId, cancellationToken).ConfigureAwait(false);
        return json is null
            ? Results.NotFound(new { error = $"Simulator instance '{deviceId}' was not found or daemon is offline." })
            : Results.Content(json, "application/json");
    }

    private static async Task<IResult> ExecuteActionAsync(
        string deviceId,
        ISimulatorDaemonClient daemonClient,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        using var doc = await ReadJsonBodyAsync(httpContext.Request, cancellationToken).ConfigureAwait(false);
        if (doc is null)
        {
            return Results.BadRequest(new { error = "Invalid JSON request body." });
        }

        var body = doc.RootElement;
        var actionJson = body.GetRawText();
        var result = await daemonClient.ExecuteActionAsync(deviceId, actionJson, cancellationToken).ConfigureAwait(false);
        if (result.DaemonOffline)
        {
            return Results.Json(new { error = result.Message ?? "Simulator daemon is offline." }, statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        if (result.NotFound)
        {
            return Results.NotFound(new { error = result.Message ?? $"Simulator instance '{deviceId}' not found." });
        }

        if (!result.Ok)
        {
            return Results.BadRequest(new { error = result.Message });
        }

        var actionName = body.ValueKind == JsonValueKind.Object && body.TryGetProperty("action", out var actProp)
            ? actProp.GetString()
            : "unknown";

        await AuditLogHelper.RecordAsync(
                auditLogRepository, httpContext, timeProvider,
                "SIM_ACTION", deviceId, $"action={actionName}",
                succeeded: true, cancellationToken)
            .ConfigureAwait(false);

        return string.IsNullOrWhiteSpace(result.DataJson)
            ? Results.Ok(new { ok = true, message = result.Message })
            : Results.Content(result.DataJson, "application/json");
    }

    private static async Task<IResult> ApplyFaultAsync(
        string deviceId,
        ISimulatorDaemonClient daemonClient,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        using var doc = await ReadJsonBodyAsync(httpContext.Request, cancellationToken).ConfigureAwait(false);
        if (doc is null)
        {
            return Results.BadRequest(new { error = "Invalid JSON request body." });
        }

        var body = doc.RootElement;
        var faultType = TryGetString(body, "faultType");
        if (string.IsNullOrWhiteSpace(faultType))
        {
            return Results.BadRequest(new { error = "faultType is required." });
        }

        var request = new SimulatorFaultRequest(
            DeviceId: deviceId,
            FaultType: faultType.Trim(),
            LatencyMs: TryGetInt(body, "latencyMs"),
            InputIndex: TryGetInt(body, "inputIndex"),
            Enabled: TryGetBool(body, "enabled"),
            Percent: TryGetInt(body, "percent"));

        var result = await daemonClient.ApplyFaultAsync(request, cancellationToken).ConfigureAwait(false);
        if (result.DaemonOffline)
        {
            return Results.Json(new { error = result.Message ?? "Simulator daemon is offline." }, statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        if (result.NotFound)
        {
            return Results.NotFound(new { error = result.Message ?? $"Simulator instance '{deviceId}' not found." });
        }

        if (!result.Ok)
        {
            return Results.BadRequest(new { error = result.Message });
        }

        await AuditLogHelper.RecordAsync(
                auditLogRepository, httpContext, timeProvider,
                "SIM_FAULT", deviceId, $"faultType={request.FaultType}",
                succeeded: true, cancellationToken)
            .ConfigureAwait(false);

        return string.IsNullOrWhiteSpace(result.DataJson)
            ? Results.Ok(new { ok = true, message = result.Message })
            : Results.Content(result.DataJson, "application/json");
    }

    private static async Task<JsonDocument?> ReadJsonBodyAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        try
        {
            return await JsonDocument.ParseAsync(request.Body, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? TryGetString(JsonElement el, string name)
    {
        if (el.ValueKind != JsonValueKind.Object) return null;
        foreach (var prop in el.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase) && prop.Value.ValueKind == JsonValueKind.String)
            {
                return prop.Value.GetString();
            }
        }
        return null;
    }

    private static int? TryGetInt(JsonElement el, string name)
    {
        if (el.ValueKind != JsonValueKind.Object) return null;
        foreach (var prop in el.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase) &&
                prop.Value.ValueKind == JsonValueKind.Number &&
                prop.Value.TryGetInt32(out var val))
            {
                return val;
            }
        }
        return null;
    }

    private static bool? TryGetBool(JsonElement el, string name)
    {
        if (el.ValueKind != JsonValueKind.Object) return null;
        foreach (var prop in el.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase) &&
                prop.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                return prop.Value.GetBoolean();
            }
        }
        return null;
    }
}
