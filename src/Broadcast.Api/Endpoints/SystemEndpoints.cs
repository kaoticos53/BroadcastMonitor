using Broadcast.Api.Security;
using Broadcast.Contracts;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;

namespace Broadcast.Api.Endpoints;

public static class SystemEndpoints
{
    public static IEndpointRouteBuilder MapSystemEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/health", (TimeProvider timeProvider) =>
            Results.Ok(new { status = "ok", timestamp = timeProvider.GetUtcNow() }))
            .AllowAnonymous();

        api.MapGet("/audit", GetAuditLogsAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        api.MapGet("/metrics/availability", GetAvailabilityMetricsAsync).RequireAuthorization(BroadcastPolicies.Viewer);

        return app;
    }

    private static async Task<IResult> GetAuditLogsAsync(
        string? action,
        string? actor,
        int? limit,
        IAuditLogRepository auditLogRepository,
        CancellationToken cancellationToken)
    {
        var effectiveLimit = limit ?? 100;
        if (effectiveLimit <= 0)
        {
            return Results.BadRequest(new { error = "'limit' must be greater than zero." });
        }

        var entries = await auditLogRepository
            .QueryAsync(action, actor, Math.Min(effectiveLimit, 1000), cancellationToken)
            .ConfigureAwait(false);

        return Results.Ok(entries);
    }

    private static async Task<IResult> GetAvailabilityMetricsAsync(
        string? window,
        IDeviceRepository deviceRepository,
        IDeviceRegistry deviceRegistry,
        IMonitoringStateStore stateStore,
        IAlarmRepository alarmRepository,
        IAlarmHistoryRepository alarmHistoryRepository,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!AvailabilityCalculator.TryParseWindow(window, out var normalizedWindow, out var duration))
        {
            return Results.BadRequest(new { error = "Invalid window. Supported values: 1h, 24h, 7d." });
        }

        var persisted = await deviceRepository.GetAllAsync(cancellationToken).ConfigureAwait(false);
        var byId = new Dictionary<string, Device>(StringComparer.Ordinal);
        foreach (var device in persisted)
        {
            var driver = deviceRegistry.GetDriver(device.Id);
            var connState = driver?.ConnectionState
                ?? stateStore.GetConnectionState(device.Id)
                ?? device.ConnectionState;
            byId[device.Id] = device with { ConnectionState = connState };
        }

        foreach (var driver in deviceRegistry.GetDrivers())
        {
            if (!byId.ContainsKey(driver.Device.Id))
            {
                byId[driver.Device.Id] = driver.Device with { ConnectionState = driver.ConnectionState };
            }
        }

        var history = await alarmHistoryRepository.QueryAsync(deviceId: null, limit: 1000, cancellationToken)
            .ConfigureAwait(false);
        var activeAlarms = await alarmRepository.GetAllAsync(deviceId: null, state: null, cancellationToken)
            .ConfigureAwait(false);

        var report = AvailabilityCalculator.Calculate(
            normalizedWindow,
            duration,
            timeProvider.GetUtcNow(),
            byId.Values.ToArray(),
            history,
            activeAlarms);

        return Results.Ok(report);
    }
}
