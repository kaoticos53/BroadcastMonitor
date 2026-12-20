using Broadcast.Api.Hubs;
using Broadcast.Api.Models;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;
using Microsoft.AspNetCore.SignalR;

namespace Broadcast.Api.Endpoints;

public static class MonitoringEndpoints
{
    public static IEndpointRouteBuilder MapMonitoringEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/health", (TimeProvider timeProvider) =>
            Results.Ok(new { status = "ok", timestamp = timeProvider.GetUtcNow() }));

        api.MapGet("/devices", GetDevicesAsync);
        api.MapGet("/devices/{deviceId}", GetDeviceByIdAsync);
        api.MapPost("/devices", UpsertDeviceAsync);
        api.MapDelete("/devices/{deviceId}", DeleteDeviceAsync);

        api.MapGet("/devices/{deviceId}/parameters", GetParametersAsync);
        api.MapGet("/devices/{deviceId}/history", GetDeviceHistoryAsync);
        api.MapGet("/devices/{deviceId}/ports", GetPortsAsync);
        api.MapGet("/devices/{deviceId}/crosspoints", GetCrosspointsAsync);
        api.MapPost("/devices/{deviceId}/crosspoints/route", RouteCrosspointAsync);
        api.MapPost("/devices/{deviceId}/take", RouteCrosspointAsync);
        api.MapGet("/devices/{deviceId}/tallies", GetTalliesAsync);
        api.MapPost("/devices/{deviceId}/tallies", SendTallyAsync);
        api.MapPost("/devices/{deviceId}/commands", ExecuteCommandAsync);

        api.MapGet("/alarms", GetAlarmsAsync);
        api.MapGet("/alarms/history", GetAlarmHistoryAsync);
        api.MapPost("/alarms/{alarmId}/acknowledge", AcknowledgeAlarmAsync);
        api.MapPost("/alarms/{alarmId}/ack", AcknowledgeAlarmAsync);

        api.MapGet("/topology", GetTopologyAsync);
        api.MapPut("/topology", SaveTopologyAsync);

        return app;
    }

    private static async Task<IResult> GetDevicesAsync(
        IDeviceRepository deviceRepository,
        IDeviceRegistry deviceRegistry,
        IMonitoringStateStore stateStore,
        CancellationToken cancellationToken)
    {
        var persisted = await deviceRepository.GetAllAsync(cancellationToken).ConfigureAwait(false);
        var byId = new Dictionary<string, DeviceSummaryDto>(StringComparer.Ordinal);

        foreach (var device in persisted)
        {
            var driver = deviceRegistry.GetDriver(device.Id);
            var state = driver?.ConnectionState
                ?? stateStore.GetConnectionState(device.Id)
                ?? device.ConnectionState;
            var capabilities = driver is null ? Array.Empty<string>() : deviceRegistry.GetCapabilities(device.Id);

            byId[device.Id] = ToSummary(device, state, capabilities);
        }

        foreach (var driver in deviceRegistry.GetDrivers())
        {
            var device = driver.Device;
            if (!byId.ContainsKey(device.Id))
            {
                byId[device.Id] = ToSummary(
                    device,
                    driver.ConnectionState,
                    deviceRegistry.GetCapabilities(device.Id));
            }
        }

        return Results.Ok(byId.Values.OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToArray());
    }

    private static async Task<IResult> GetDeviceByIdAsync(
        string deviceId,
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

        var device = persisted ?? driver!.Device;
        var state = driver?.ConnectionState
            ?? stateStore.GetConnectionState(device.Id)
            ?? device.ConnectionState;
        var capabilities = driver is null ? Array.Empty<string>() : deviceRegistry.GetCapabilities(device.Id);

        return Results.Ok(ToSummary(device, state, capabilities));
    }

    private static async Task<IResult> UpsertDeviceAsync(
        UpsertDeviceRequest request,
        IDeviceRepository deviceRepository,
        IDeviceRegistry deviceRegistry,
        IMonitoringStateStore stateStore,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Id) ||
            string.IsNullOrWhiteSpace(request.Name) ||
            string.IsNullOrWhiteSpace(request.DeviceType) ||
            string.IsNullOrWhiteSpace(request.Protocol) ||
            string.IsNullOrWhiteSpace(request.Endpoint))
        {
            return Results.BadRequest(new { error = "Id, Name, DeviceType, Protocol, and Endpoint are required." });
        }

        var existing = await deviceRepository.GetByIdAsync(request.Id, cancellationToken).ConfigureAwait(false);
        var driver = deviceRegistry.GetDriver(request.Id);
        var state = driver?.ConnectionState
            ?? stateStore.GetConnectionState(request.Id)
            ?? existing?.ConnectionState
            ?? ConnectionState.Disconnected;

        var device = new Device(
            Id: request.Id,
            Name: request.Name,
            DeviceType: request.DeviceType,
            Protocol: request.Protocol,
            Endpoint: request.Endpoint,
            ConnectionState: state,
            ProfileName: request.ProfileName,
            Metadata: request.Metadata);

        await deviceRepository.UpsertAsync(device, cancellationToken).ConfigureAwait(false);

        var capabilities = driver is null ? Array.Empty<string>() : deviceRegistry.GetCapabilities(device.Id);
        return Results.Created($"/api/devices/{device.Id}", ToSummary(device, state, capabilities));
    }

    private static async Task<IResult> DeleteDeviceAsync(
        string deviceId,
        IDeviceRepository deviceRepository,
        IDeviceRegistry deviceRegistry,
        CancellationToken cancellationToken)
    {
        var deletedFromDb = await deviceRepository.DeleteAsync(deviceId, cancellationToken).ConfigureAwait(false);
        var removedFromRegistry = deviceRegistry.Unregister(deviceId);

        return deletedFromDb || removedFromRegistry
            ? Results.NoContent()
            : Results.NotFound(new { error = $"Device '{deviceId}' was not found." });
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

    private static async Task<IResult> GetPortsAsync(
        string deviceId,
        IDeviceRepository deviceRepository,
        IDeviceRegistry deviceRegistry,
        CancellationToken cancellationToken)
    {
        var driver = deviceRegistry.GetDriver(deviceId);
        if (driver is null)
        {
            var persisted = await deviceRepository.GetByIdAsync(deviceId, cancellationToken).ConfigureAwait(false);
            return persisted is null
                ? Results.NotFound(new { error = $"Device '{deviceId}' was not found." })
                : Results.BadRequest(new { error = $"Device '{deviceId}' does not have an active RouterControl driver." });
        }

        if (driver is not IRouterControl routerControl)
        {
            return Results.BadRequest(new { error = $"Device '{deviceId}' does not support RouterControl." });
        }

        var ports = await routerControl.GetPortsAsync(cancellationToken).ConfigureAwait(false);
        return Results.Ok(ports);
    }

    private static async Task<IResult> GetCrosspointsAsync(
        string deviceId,
        IDeviceRepository deviceRepository,
        IDeviceRegistry deviceRegistry,
        IMonitoringStateStore stateStore,
        CancellationToken cancellationToken)
    {
        var driver = deviceRegistry.GetDriver(deviceId);
        if (driver is IRouterControl routerControl)
        {
            var crosspoints = await routerControl.GetCrosspointsAsync(cancellationToken).ConfigureAwait(false);
            return Results.Ok(crosspoints);
        }

        if (driver is not null)
        {
            return Results.BadRequest(new { error = $"Device '{deviceId}' does not support RouterControl." });
        }

        var persisted = await deviceRepository.GetByIdAsync(deviceId, cancellationToken).ConfigureAwait(false);
        if (persisted is null)
        {
            return Results.NotFound(new { error = $"Device '{deviceId}' was not found." });
        }

        return Results.Ok(stateStore.GetCrosspoints(deviceId));
    }

    private static async Task<IResult> RouteCrosspointAsync(
        string deviceId,
        RouteCrosspointRequest request,
        IDeviceRepository deviceRepository,
        IDeviceRegistry deviceRegistry,
        CancellationToken cancellationToken)
    {
        var driver = deviceRegistry.GetDriver(deviceId);
        if (driver is null)
        {
            var persisted = await deviceRepository.GetByIdAsync(deviceId, cancellationToken).ConfigureAwait(false);
            return persisted is null
                ? Results.NotFound(new { error = $"Device '{deviceId}' was not found." })
                : Results.BadRequest(new { error = $"Device '{deviceId}' does not have an active RouterControl driver." });
        }

        if (driver is not IRouterControl routerControl)
        {
            return Results.BadRequest(new { error = $"Device '{deviceId}' does not support RouterControl." });
        }

        try
        {
            var crosspoint = await routerControl.RouteAsync(
                    request.DestinationIndex,
                    request.SourceIndex,
                    request.Level,
                    cancellationToken)
                .ConfigureAwait(false);
            return Results.Ok(crosspoint);
        }
        catch (ArgumentOutOfRangeException ex)
        {
            return Results.BadRequest(new { error = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Results.Conflict(new { error = ex.Message });
        }
    }

    private static async Task<IResult> GetTalliesAsync(
        string deviceId,
        IDeviceRepository deviceRepository,
        IDeviceRegistry deviceRegistry,
        CancellationToken cancellationToken)
    {
        var driver = deviceRegistry.GetDriver(deviceId);
        if (driver is null)
        {
            var persisted = await deviceRepository.GetByIdAsync(deviceId, cancellationToken).ConfigureAwait(false);
            return persisted is null
                ? Results.NotFound(new { error = $"Device '{deviceId}' was not found." })
                : Results.BadRequest(new { error = $"Device '{deviceId}' does not have an active TallyDisplay driver." });
        }

        if (driver is not ITallyDisplay tallyDisplay)
        {
            return Results.BadRequest(new { error = $"Device '{deviceId}' does not support TallyDisplay." });
        }

        var displays = await tallyDisplay.GetDisplaysAsync(cancellationToken).ConfigureAwait(false);
        return Results.Ok(displays);
    }

    private static async Task<IResult> SendTallyAsync(
        string deviceId,
        SendUmdRequest request,
        IDeviceRepository deviceRepository,
        IDeviceRegistry deviceRegistry,
        CancellationToken cancellationToken)
    {
        var driver = deviceRegistry.GetDriver(deviceId);
        if (driver is null)
        {
            var persisted = await deviceRepository.GetByIdAsync(deviceId, cancellationToken).ConfigureAwait(false);
            return persisted is null
                ? Results.NotFound(new { error = $"Device '{deviceId}' was not found." })
                : Results.BadRequest(new { error = $"Device '{deviceId}' does not have an active TallyDisplay driver." });
        }

        if (driver is not ITallyDisplay tallyDisplay)
        {
            return Results.BadRequest(new { error = $"Device '{deviceId}' does not support TallyDisplay." });
        }

        if (request.Index < 0)
        {
            return Results.BadRequest(new { error = "Index must be greater than or equal to zero." });
        }

        if (request.Screen < 0)
        {
            return Results.BadRequest(new { error = "Screen must be greater than or equal to zero." });
        }

        var update = new UmdUpdate(
            Index: request.Index,
            Text: request.Text ?? string.Empty,
            LeftTally: request.LeftTally,
            RightTally: request.RightTally,
            TextTally: request.TextTally,
            Screen: request.Screen);

        try
        {
            await tallyDisplay.SendUmdAsync(update, cancellationToken).ConfigureAwait(false);
            return Results.Ok(update);
        }
        catch (ArgumentException ex)
        {
            return Results.BadRequest(new { error = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Results.Conflict(new { error = ex.Message });
        }
    }

    private static async Task<IResult> ExecuteCommandAsync(
        string deviceId,
        ExecuteCommandRequest request,
        IDeviceRegistry deviceRegistry,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Action))
        {
            return Results.BadRequest(new { error = "Command action is required." });
        }

        var driver = deviceRegistry.GetDriver(deviceId);
        if (driver is null)
        {
            return Results.NotFound(new { error = $"Active driver for device '{deviceId}' was not found." });
        }

        var command = new Command(
            Id: Guid.NewGuid().ToString("N"),
            DeviceId: deviceId,
            Action: request.Action,
            Arguments: request.Arguments,
            CreatedAt: timeProvider.GetUtcNow());

        var result = await driver.ExecuteCommandAsync(command, cancellationToken).ConfigureAwait(false);
        return Results.Ok(result);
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
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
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
                                request?.AcknowledgedBy,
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

                        return Results.Ok(driverAcked);
                    }
                }
            }

            var existing = await alarmRepository.GetByIdAsync(alarmId, cancellationToken).ConfigureAwait(false);
            if (existing is null)
            {
                return Results.NotFound(new { error = $"Alarm '{alarmId}' was not found." });
            }

            var acked = existing.Acknowledge(request?.AcknowledgedBy, timeProvider.GetUtcNow());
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

            return Results.Ok(acked);
        }
        catch (InvalidOperationException ex)
        {
            return Results.Conflict(new { error = ex.Message });
        }
    }

    private static async Task<IResult> GetTopologyAsync(
        ITopologyRepository topologyRepository,
        CancellationToken cancellationToken)
    {
        var layout = await topologyRepository.GetAsync(cancellationToken).ConfigureAwait(false);
        return Results.Ok(layout);
    }

    private static async Task<IResult> SaveTopologyAsync(
        SaveTopologyRequest request,
        ITopologyRepository topologyRepository,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var nodes = request.Nodes ?? [];
        var edges = request.Edges ?? [];

        foreach (var node in nodes)
        {
            if (string.IsNullOrWhiteSpace(node.DeviceId))
            {
                return Results.BadRequest(new { error = "Every topology node must have a non-empty DeviceId." });
            }

            if (!double.IsFinite(node.X) || !double.IsFinite(node.Y))
            {
                return Results.BadRequest(new { error = $"Topology node '{node.DeviceId}' has non-finite coordinates." });
            }
        }

        foreach (var edge in edges)
        {
            if (string.IsNullOrWhiteSpace(edge.Id) ||
                string.IsNullOrWhiteSpace(edge.SourceDeviceId) ||
                string.IsNullOrWhiteSpace(edge.TargetDeviceId))
            {
                return Results.BadRequest(new { error = "Every topology edge must have non-empty Id, SourceDeviceId, and TargetDeviceId." });
            }
        }

        var saved = await topologyRepository.SaveAsync(
                new TopologyLayout(nodes, edges, timeProvider.GetUtcNow()),
                cancellationToken)
            .ConfigureAwait(false);

        return Results.Ok(saved);
    }

    private static DeviceSummaryDto ToSummary(
        Device device,
        ConnectionState connectionState,
        IReadOnlyList<string> capabilities) =>
        new(
            Id: device.Id,
            Name: device.Name,
            DeviceType: device.DeviceType,
            Protocol: device.Protocol,
            Endpoint: device.Endpoint,
            ConnectionState: connectionState,
            ProfileName: device.ProfileName,
            Metadata: device.Metadata,
            Capabilities: capabilities);
}
