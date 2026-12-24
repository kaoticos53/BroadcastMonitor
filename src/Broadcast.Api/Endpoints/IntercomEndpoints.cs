using System.Net.WebSockets;
using Broadcast.Api.Models;
using Broadcast.Api.Security;
using Broadcast.Contracts;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;

namespace Broadcast.Api.Endpoints;

public static class IntercomEndpoints
{
    public static IEndpointRouteBuilder MapIntercomEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/devices/{deviceId}/intercom");

        group.MapGet("/", GetIntercomStateAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        group.MapPost("/keys/{keyIndex:int}", SetIntercomKeyAsync).RequireAuthorization(BroadcastPolicies.Operator);
        group.MapGet("/audio", StreamAudioAsync).RequireAuthorization(BroadcastPolicies.Viewer);

        return app;
    }

    private static async Task<IResult> GetIntercomStateAsync(
        string deviceId,
        IDeviceRegistry deviceRegistry,
        IMonitoringStateStore stateStore,
        IDeviceRepository deviceRepository,
        CancellationToken cancellationToken)
    {
        var driver = deviceRegistry.GetDriver(deviceId);
        if (driver is IIntercomPanelControl intercom)
        {
            var state = await intercom.GetPanelStateAsync(cancellationToken).ConfigureAwait(false);
            return Results.Ok(state);
        }

        if (driver is not null)
        {
            return Results.BadRequest(new { error = $"Device '{deviceId}' does not support IntercomPanelControl." });
        }

        var cached = stateStore.GetIntercomState(deviceId);
        if (cached is not null)
        {
            return Results.Ok(cached);
        }

        var persisted = await deviceRepository.GetByIdAsync(deviceId, cancellationToken).ConfigureAwait(false);
        return persisted is null
            ? Results.NotFound(new { error = $"Device '{deviceId}' was not found." })
            : Results.BadRequest(new { error = $"Device '{deviceId}' does not have an active IntercomPanelControl driver." });
    }

    private static async Task<IResult> SetIntercomKeyAsync(
        string deviceId,
        int keyIndex,
        SetIntercomKeyRequest request,
        IDeviceRegistry deviceRegistry,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var driver = deviceRegistry.GetDriver(deviceId);
        if (driver is null)
        {
            return Results.NotFound(new { error = $"Device '{deviceId}' was not found." });
        }

        if (driver is not IIntercomPanelControl intercom)
        {
            return Results.BadRequest(new { error = $"Device '{deviceId}' does not support IntercomPanelControl." });
        }

        try
        {
            var updated = await intercom.SetKeyAsync(keyIndex, request.Pressed, cancellationToken).ConfigureAwait(false);
            await AuditLogHelper.RecordAsync(
                    auditLogRepository, httpContext, timeProvider,
                    "INTERCOM_KEY", deviceId, $"key={keyIndex} pressed={request.Pressed}",
                    succeeded: true, cancellationToken)
                .ConfigureAwait(false);
            return Results.Ok(updated);
        }
        catch (ArgumentOutOfRangeException ex)
        {
            return Results.BadRequest(new { error = ex.Message });
        }
    }

    private static async Task StreamAudioAsync(
        string deviceId,
        HttpContext httpContext,
        IDeviceRegistry deviceRegistry,
        CancellationToken cancellationToken)
    {
        if (!httpContext.WebSockets.IsWebSocketRequest)
        {
            httpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        var driver = deviceRegistry.GetDriver(deviceId);
        if (driver is not IIntercomPanelControl intercom)
        {
            httpContext.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        using var ws = await httpContext.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, httpContext.RequestAborted);

        try
        {
            await foreach (var pcmChunk in intercom.SubscribeAudioAsync(linkedCts.Token).ConfigureAwait(false))
            {
                if (ws.State != WebSocketState.Open)
                {
                    break;
                }

                await ws.SendAsync(pcmChunk, WebSocketMessageType.Binary, endOfMessage: true, linkedCts.Token)
                    .ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Normal client disconnect.
        }
        catch (WebSocketException)
        {
            // Client closed socket.
        }
    }
}
