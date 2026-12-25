using Broadcast.Api.Hubs;
using Broadcast.Api.Models;
using Broadcast.Api.Security;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;
using Microsoft.AspNetCore.SignalR;

namespace Broadcast.Api.Endpoints;

public static class TelemetryAndAlarmEndpoints
{
    public static IEndpointRouteBuilder MapTelemetryAndAlarmEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/devices/{deviceId}/parameters", GetParametersAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        api.MapGet("/devices/{deviceId}/history", GetDeviceHistoryAsync).RequireAuthorization(BroadcastPolicies.Viewer);

        api.MapGet("/alarms", GetAlarmsAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        api.MapGet("/alarms/history", GetAlarmHistoryAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        api.MapPost("/alarms/{alarmId}/acknowledge", AcknowledgeAlarmAsync).RequireAuthorization(BroadcastPolicies.Operator);
        api.MapPost("/alarms/{alarmId}/ack", AcknowledgeAlarmAsync).RequireAuthorization(BroadcastPolicies.Operator);

        return app;
    }

    private static async Task<IResult> GetParametersAsync(
        string deviceId,
        bool? refresh,
        IDeviceRepository deviceRepository,
        IDeviceRegistry deviceRegistry,
        IMonitoringStateStore stateStore,
        CancellationToken cancellationToken)
    {
        var driver = deviceRegistry.GetDriver(deviceId);
        var persisted = await deviceRepository.GetByIdAsync(deviceId, cancellationToken).ConfigureAwait(false);

        if (driver is null && persisted is null)
        {
            return Results.NotFound(new { error = $"Device '{deviceId}' was not found." });
        }

        if (refresh == true && driver is ITelemetryProvider telemetryProvider)
        {
            var polled = await telemetryProvider.PollParametersAsync(cancellationToken).ConfigureAwait(false);
            return Results.Ok(polled);
        }

        return Results.Ok(stateStore.GetParameters(deviceId));
    }

    private static async Task<IResult> GetDeviceHistoryAsync(
        string deviceId,
        string? parameterId,
        DateTimeOffset? from,
        DateTimeOffset? to,
        ITelemetryHistoryRepository historyRepository,
        CancellationToken cancellationToken)
    {
        if (from.HasValue && to.HasValue && from.Value > to.Value)
        {
            return Results.BadRequest(new { error = "'from' must be earlier than or equal to 'to'." });
        }

        var samples = await historyRepository
            .QueryAsync(deviceId, parameterId, from, to, cancellationToken)
            .ConfigureAwait(false);

        return Results.Ok(samples);
    }

    private static async Task<IResult> GetAlarmHistoryAsync(
        string? deviceId,
        int? limit,
        IAlarmHistoryRepository alarmHistoryRepository,
        CancellationToken cancellationToken)
    {
        var effectiveLimit = limit ?? 100;
        if (effectiveLimit <= 0)
        {
            return Results.BadRequest(new { error = "'limit' must be greater than zero." });
        }

        var entries = await alarmHistoryRepository
            .QueryAsync(deviceId, Math.Min(effectiveLimit, 1000), cancellationToken)
            .ConfigureAwait(false);

        return Results.Ok(entries);
    }

    private static async Task<IResult> GetAlarmsAsync(
        string? deviceId,
        AlarmState? state,
        IAlarmRepository alarmRepository,
        CancellationToken cancellationToken)
    {
        var alarms = await alarmRepository.GetAllAsync(deviceId, state, cancellationToken).ConfigureAwait(false);
        return Results.Ok(alarms);
    }

    private static async Task<IResult> AcknowledgeAlarmAsync(
        string alarmId,
        AcknowledgeAlarmRequest? request,
        IAlarmRepository alarmRepository,
        IDeviceRegistry deviceRegistry,
        IEventBus eventBus,
        IHubContext<MonitoringHub> hubContext,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var (actor, _) = AuditLogHelper.ResolveActor(httpContext);
        var acknowledgedBy = string.IsNullOrWhiteSpace(request?.AcknowledgedBy) ? actor : request.AcknowledgedBy;
        try
        {
            foreach (var driver in deviceRegistry.GetDrivers())
            {
                if (driver is IAlarmSource alarmSource)
                {
                    var active = await alarmSource.GetActiveAlarmsAsync(cancellationToken).ConfigureAwait(false);
                    if (active.Any(a => string.Equals(a.Id, alarmId, StringComparison.Ordinal)))
                    {
                        var driverAcked = await alarmSource.AcknowledgeAlarmAsync(
                                alarmId,
                                acknowledgedBy,
                                cancellationToken)
                            .ConfigureAwait(false);

                        await alarmRepository.UpsertAsync(driverAcked, cancellationToken).ConfigureAwait(false);
                        await eventBus.PublishAsync(
                                new AlarmAcknowledgedEvent(
                                    driverAcked.DeviceId,
                                    driverAcked,
                                    driverAcked.AckedAt ?? timeProvider.GetUtcNow()),
                                cancellationToken)
                            .ConfigureAwait(false);
                        await hubContext.Clients.All
                            .SendAsync(MonitoringHubEvents.AlarmAcknowledged, driverAcked, cancellationToken)
                            .ConfigureAwait(false);
                        await AuditLogHelper.RecordAsync(
                                auditLogRepository, httpContext, timeProvider,
                                "ALARM_ACK", alarmId, $"device={driverAcked.DeviceId}",
                                succeeded: true, cancellationToken)
                            .ConfigureAwait(false);

                        return Results.Ok(driverAcked);
                    }
                }
            }

            var existing = await alarmRepository.GetByIdAsync(alarmId, cancellationToken).ConfigureAwait(false);
            if (existing is null)
            {
                return Results.NotFound(new { error = $"Alarm '{alarmId}' was not found." });
            }

            var acked = existing.Acknowledge(acknowledgedBy, timeProvider.GetUtcNow());
            await alarmRepository.UpsertAsync(acked, cancellationToken).ConfigureAwait(false);
            await eventBus.PublishAsync(
                    new AlarmAcknowledgedEvent(
                        acked.DeviceId,
                        acked,
                        acked.AckedAt ?? timeProvider.GetUtcNow()),
                    cancellationToken)
                .ConfigureAwait(false);
            await hubContext.Clients.All
                .SendAsync(MonitoringHubEvents.AlarmAcknowledged, acked, cancellationToken)
                .ConfigureAwait(false);
            await AuditLogHelper.RecordAsync(
                    auditLogRepository, httpContext, timeProvider,
                    "ALARM_ACK", alarmId, $"device={acked.DeviceId}",
                    succeeded: true, cancellationToken)
                .ConfigureAwait(false);

            return Results.Ok(acked);
        }
        catch (InvalidOperationException ex)
        {
            return Results.Conflict(new { error = ex.Message });
        }
    }
}
