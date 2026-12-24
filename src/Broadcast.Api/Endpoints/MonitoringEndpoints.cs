using System.Text.RegularExpressions;
using Broadcast.Api.Hubs;
using Broadcast.Api.Models;
using Broadcast.Api.Security;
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
            Results.Ok(new { status = "ok", timestamp = timeProvider.GetUtcNow() }))
            .AllowAnonymous();

        api.MapGet("/devices", GetDevicesAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        api.MapGet("/devices/{deviceId}", GetDeviceByIdAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        api.MapPost("/devices", UpsertDeviceAsync).RequireAuthorization(BroadcastPolicies.Admin);
        api.MapDelete("/devices/{deviceId}", DeleteDeviceAsync).RequireAuthorization(BroadcastPolicies.Admin);

        api.MapGet("/devices/{deviceId}/parameters", GetParametersAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        api.MapGet("/devices/{deviceId}/history", GetDeviceHistoryAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        api.MapGet("/devices/{deviceId}/ports", GetPortsAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        api.MapGet("/devices/{deviceId}/crosspoints", GetCrosspointsAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        api.MapPost("/devices/{deviceId}/crosspoints/route", RouteCrosspointAsync).RequireAuthorization(BroadcastPolicies.Operator);
        api.MapPost("/devices/{deviceId}/take", RouteCrosspointAsync).RequireAuthorization(BroadcastPolicies.Operator);
        api.MapPost("/devices/{deviceId}/outputs/{destinationIndex:int}/lock", LockOutputAsync).RequireAuthorization(BroadcastPolicies.Operator);
        api.MapPost("/devices/{deviceId}/outputs/{destinationIndex:int}/unlock", UnlockOutputAsync).RequireAuthorization(BroadcastPolicies.Operator);
        api.MapGet("/devices/{deviceId}/router-config", GetRouterConfigAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        api.MapPut("/devices/{deviceId}/ports/label", SetPortLabelAsync).RequireAuthorization(BroadcastPolicies.Operator);
        api.MapGet("/devices/{deviceId}/port-labels", GetDevicePortLabelsAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        api.MapPut("/devices/{deviceId}/port-labels", UpsertDevicePortLabelAsync).RequireAuthorization(BroadcastPolicies.Operator);
        api.MapDelete("/devices/{deviceId}/port-labels", DeleteDevicePortLabelAsync).RequireAuthorization(BroadcastPolicies.Operator);
        api.MapPut("/devices/{deviceId}/router-config/take-mode", SetTakeModeAsync).RequireAuthorization(BroadcastPolicies.Admin);
        api.MapPut("/devices/{deviceId}/router-config/serial-direction", SetSerialDirectionAsync).RequireAuthorization(BroadcastPolicies.Admin);
        api.MapGet("/devices/{deviceId}/tallies", GetTalliesAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        api.MapPost("/devices/{deviceId}/tallies", SendTallyAsync).RequireAuthorization(BroadcastPolicies.Operator);
        api.MapGet("/devices/{deviceId}/switcher", GetSwitcherStateAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        api.MapPost("/devices/{deviceId}/switcher/preview", SelectSwitcherPreviewAsync).RequireAuthorization(BroadcastPolicies.Operator);
        api.MapPost("/devices/{deviceId}/switcher/program", SelectSwitcherProgramAsync).RequireAuthorization(BroadcastPolicies.Operator);
        api.MapPost("/devices/{deviceId}/switcher/cut", CutSwitcherAsync).RequireAuthorization(BroadcastPolicies.Operator);
        api.MapPost("/devices/{deviceId}/commands", ExecuteCommandAsync).RequireAuthorization(BroadcastPolicies.Operator);

        api.MapGet("/alarms", GetAlarmsAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        api.MapGet("/alarms/history", GetAlarmHistoryAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        api.MapPost("/alarms/{alarmId}/acknowledge", AcknowledgeAlarmAsync).RequireAuthorization(BroadcastPolicies.Operator);
        api.MapPost("/alarms/{alarmId}/ack", AcknowledgeAlarmAsync).RequireAuthorization(BroadcastPolicies.Operator);

        api.MapGet("/topology", GetTopologyAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        api.MapPut("/topology", SaveTopologyAsync).RequireAuthorization(BroadcastPolicies.Admin);
        api.MapGet("/topology/live-state", GetTopologyLiveStateAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        api.MapGet("/topology/drc", GetTopologyDrcAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        api.MapGet("/topology/{topologyId}/signals", GetTopologySignalsAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        api.MapGet("/topology/{topologyId}/probe", ProbeTopologyPointAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        api.MapGet("/topology/{topologyId}/port-telemetry", GetPortTelemetryAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        api.MapPost("/devices/{deviceId}/signal-state", SetDeviceSignalStateAsync).RequireAuthorization(BroadcastPolicies.Operator);
        api.MapGet("/topologies", ListTopologiesAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        api.MapGet("/topologies/{topologyId}", GetTopologyByIdAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        api.MapGet("/topologies/{topologyId}/hierarchy", GetTopologyHierarchyAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        api.MapPut("/topologies/{topologyId}", SaveTopologyByIdAsync).RequireAuthorization(BroadcastPolicies.Admin);
        api.MapDelete("/topologies/{topologyId}", DeleteTopologyByIdAsync).RequireAuthorization(BroadcastPolicies.Admin);

        api.MapGet("/salvos", GetSalvosAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        api.MapPost("/salvos", CreateSalvoAsync).RequireAuthorization(BroadcastPolicies.Admin);
        api.MapPut("/salvos/{salvoId}", UpdateSalvoAsync).RequireAuthorization(BroadcastPolicies.Admin);
        api.MapDelete("/salvos/{salvoId}", DeleteSalvoAsync).RequireAuthorization(BroadcastPolicies.Admin);
        api.MapPost("/salvos/{salvoId}/execute", ExecuteSalvoAsync).RequireAuthorization(BroadcastPolicies.Operator);

        api.MapGet("/audit", GetAuditLogsAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        api.MapGet("/metrics/availability", GetAvailabilityMetricsAsync).RequireAuthorization(BroadcastPolicies.Viewer);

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
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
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
        await AuditLogHelper.RecordAsync(
                auditLogRepository, httpContext, timeProvider,
                "DEVICE_UPSERT", device.Id, $"protocol={device.Protocol} endpoint={device.Endpoint}",
                succeeded: true, cancellationToken)
            .ConfigureAwait(false);

        var capabilities = driver is null ? Array.Empty<string>() : deviceRegistry.GetCapabilities(device.Id);
        return Results.Created($"/api/devices/{device.Id}", ToSummary(device, state, capabilities));
    }

    private static async Task<IResult> DeleteDeviceAsync(
        string deviceId,
        IDeviceRepository deviceRepository,
        IDeviceRegistry deviceRegistry,
        IPortLabelRepository portLabelRepository,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var deletedFromDb = await deviceRepository.DeleteAsync(deviceId, cancellationToken).ConfigureAwait(false);
        var removedFromRegistry = deviceRegistry.Unregister(deviceId);

        if (deletedFromDb || removedFromRegistry)
        {
            var staleLabels = await portLabelRepository.GetByDeviceAsync(deviceId, cancellationToken).ConfigureAwait(false);
            foreach (var label in staleLabels)
            {
                await portLabelRepository
                    .DeleteAsync(deviceId, label.Direction, label.Level, label.PortIndex, cancellationToken)
                    .ConfigureAwait(false);
            }

            await AuditLogHelper.RecordAsync(
                    auditLogRepository, httpContext, timeProvider,
                    "DEVICE_DELETE", deviceId, "Deleted device",
                    succeeded: true, cancellationToken)
                .ConfigureAwait(false);
            return Results.NoContent();
        }

        return Results.NotFound(new { error = $"Device '{deviceId}' was not found." });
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
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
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
            await AuditLogHelper.RecordAsync(
                    auditLogRepository, httpContext, timeProvider,
                    "ROUTE_TAKE", deviceId, $"level={request.Level} dest={request.DestinationIndex} src={request.SourceIndex}",
                    succeeded: true, cancellationToken)
                .ConfigureAwait(false);
            return Results.Ok(crosspoint);
        }
        catch (ArgumentOutOfRangeException ex)
        {
            return Results.BadRequest(new { error = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            await AuditLogHelper.RecordAsync(
                    auditLogRepository, httpContext, timeProvider,
                    "ROUTE_TAKE", deviceId, ex.Message,
                    succeeded: false, cancellationToken)
                .ConfigureAwait(false);
            return Results.Conflict(new { error = ex.Message });
        }
    }

    private static Task<IResult> LockOutputAsync(
        string deviceId,
        int destinationIndex,
        SetOutputLockRequest? request,
        IDeviceRepository deviceRepository,
        IDeviceRegistry deviceRegistry,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken) =>
        SetOutputLockCoreAsync(
            deviceId,
            destinationIndex,
            isLocked: true,
            level: request?.Level ?? "Video",
            forceUnlock: false,
            deviceRepository,
            deviceRegistry,
            auditLogRepository,
            httpContext,
            timeProvider,
            cancellationToken);

    private static Task<IResult> UnlockOutputAsync(
        string deviceId,
        int destinationIndex,
        SetOutputLockRequest? request,
        IDeviceRepository deviceRepository,
        IDeviceRegistry deviceRegistry,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken) =>
        SetOutputLockCoreAsync(
            deviceId,
            destinationIndex,
            isLocked: false,
            level: request?.Level ?? "Video",
            forceUnlock: request?.ForceUnlock ?? false,
            deviceRepository,
            deviceRegistry,
            auditLogRepository,
            httpContext,
            timeProvider,
            cancellationToken);

    private static async Task<IResult> SetOutputLockCoreAsync(
        string deviceId,
        int destinationIndex,
        bool isLocked,
        string level,
        bool forceUnlock,
        IDeviceRepository deviceRepository,
        IDeviceRegistry deviceRegistry,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var driver = deviceRegistry.GetDriver(deviceId);
        if (driver is null)
        {
            var persisted = await deviceRepository.GetByIdAsync(deviceId, cancellationToken).ConfigureAwait(false);
            return persisted is null
                ? Results.NotFound(new { error = $"Device '{deviceId}' was not found." })
                : Results.BadRequest(new { error = $"Device '{deviceId}' does not have an active RouterLockControl driver." });
        }

        if (driver is not IRouterLockControl lockControl)
        {
            return Results.BadRequest(new { error = $"Device '{deviceId}' does not support RouterLockControl." });
        }

        var action = isLocked ? "OUTPUT_LOCK" : "OUTPUT_UNLOCK";
        try
        {
            var crosspoint = await lockControl.SetOutputLockAsync(
                    destinationIndex,
                    isLocked,
                    level,
                    forceUnlock,
                    cancellationToken)
                .ConfigureAwait(false);
            await AuditLogHelper.RecordAsync(
                    auditLogRepository, httpContext, timeProvider,
                    action, deviceId, $"level={level} dest={destinationIndex} force={forceUnlock}",
                    succeeded: true, cancellationToken)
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

    private static async Task<IResult> GetRouterConfigAsync(
        string deviceId,
        IDeviceRepository deviceRepository,
        IDeviceRegistry deviceRegistry,
        IMonitoringStateStore stateStore,
        CancellationToken cancellationToken)
    {
        var driver = deviceRegistry.GetDriver(deviceId);
        if (driver is IRouterConfigurationControl configControl)
        {
            var config = await configControl.GetConfigurationAsync(cancellationToken).ConfigureAwait(false);
            return Results.Ok(config);
        }

        if (driver is not null)
        {
            return Results.BadRequest(new { error = $"Device '{deviceId}' does not support RouterConfigurationControl." });
        }

        var persisted = await deviceRepository.GetByIdAsync(deviceId, cancellationToken).ConfigureAwait(false);
        if (persisted is null)
        {
            return Results.NotFound(new { error = $"Device '{deviceId}' was not found." });
        }

        var cached = stateStore.GetRouterConfiguration(deviceId);
        return cached is not null
            ? Results.Ok(cached)
            : Results.BadRequest(new { error = $"Device '{deviceId}' does not have an active RouterConfigurationControl driver." });
    }

    private static async Task<IResult> SetPortLabelAsync(
        string deviceId,
        SetPortLabelRequest request,
        IDeviceRepository deviceRepository,
        IDeviceRegistry deviceRegistry,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var driver = deviceRegistry.GetDriver(deviceId);
        if (driver is null)
        {
            var persisted = await deviceRepository.GetByIdAsync(deviceId, cancellationToken).ConfigureAwait(false);
            return persisted is null
                ? Results.NotFound(new { error = $"Device '{deviceId}' was not found." })
                : Results.BadRequest(new { error = $"Device '{deviceId}' does not have an active RouterConfigurationControl driver." });
        }

        if (driver is not IRouterConfigurationControl configControl)
        {
            return Results.BadRequest(new { error = $"Device '{deviceId}' does not support RouterConfigurationControl." });
        }

        try
        {
            var level = string.IsNullOrWhiteSpace(request.Level) ? "Video" : request.Level;
            await configControl.SetPortLabelAsync(request.Direction, request.Index, request.Label, level, cancellationToken)
                .ConfigureAwait(false);
            await AuditLogHelper.RecordAsync(
                    auditLogRepository, httpContext, timeProvider,
                    "ROUTER_LABEL_SET", deviceId, $"dir={request.Direction} level={level} idx={request.Index} label={request.Label}",
                    succeeded: true, cancellationToken)
                .ConfigureAwait(false);
            return Results.Ok(new { deviceId, request.Direction, level, request.Index, request.Label });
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

    private static async Task<IResult> SetTakeModeAsync(
        string deviceId,
        SetTakeModeRequest request,
        IDeviceRepository deviceRepository,
        IDeviceRegistry deviceRegistry,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var driver = deviceRegistry.GetDriver(deviceId);
        if (driver is null)
        {
            var persisted = await deviceRepository.GetByIdAsync(deviceId, cancellationToken).ConfigureAwait(false);
            return persisted is null
                ? Results.NotFound(new { error = $"Device '{deviceId}' was not found." })
                : Results.BadRequest(new { error = $"Device '{deviceId}' does not have an active RouterConfigurationControl driver." });
        }

        if (driver is not IRouterConfigurationControl configControl)
        {
            return Results.BadRequest(new { error = $"Device '{deviceId}' does not support RouterConfigurationControl." });
        }

        try
        {
            var snapshot = await configControl.SetTakeModeAsync(request.Enabled, request.OutputIndex, cancellationToken)
                .ConfigureAwait(false);
            await AuditLogHelper.RecordAsync(
                    auditLogRepository, httpContext, timeProvider,
                    "ROUTER_CONFIG_SET", deviceId, $"takeMode={request.Enabled} outputIndex={request.OutputIndex}",
                    succeeded: true, cancellationToken)
                .ConfigureAwait(false);
            return Results.Ok(snapshot);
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

    private static async Task<IResult> SetSerialDirectionAsync(
        string deviceId,
        SetSerialDirectionRequest request,
        IDeviceRepository deviceRepository,
        IDeviceRegistry deviceRegistry,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var driver = deviceRegistry.GetDriver(deviceId);
        if (driver is null)
        {
            var persisted = await deviceRepository.GetByIdAsync(deviceId, cancellationToken).ConfigureAwait(false);
            return persisted is null
                ? Results.NotFound(new { error = $"Device '{deviceId}' was not found." })
                : Results.BadRequest(new { error = $"Device '{deviceId}' does not have an active RouterConfigurationControl driver." });
        }

        if (driver is not IRouterConfigurationControl configControl)
        {
            return Results.BadRequest(new { error = $"Device '{deviceId}' does not support RouterConfigurationControl." });
        }

        try
        {
            var snapshot = await configControl.SetSerialPortDirectionAsync(request.PortIndex, request.Direction, cancellationToken)
                .ConfigureAwait(false);
            await AuditLogHelper.RecordAsync(
                    auditLogRepository, httpContext, timeProvider,
                    "ROUTER_CONFIG_SET", deviceId, $"serialPort={request.PortIndex} direction={request.Direction}",
                    succeeded: true, cancellationToken)
                .ConfigureAwait(false);
            return Results.Ok(snapshot);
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
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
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
            await AuditLogHelper.RecordAsync(
                    auditLogRepository, httpContext, timeProvider,
                    "TALLY_SEND", deviceId, $"screen={update.Screen} index={update.Index} text={update.Text}",
                    succeeded: true, cancellationToken)
                .ConfigureAwait(false);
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

    private static async Task<IResult> GetSwitcherStateAsync(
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
                : Results.BadRequest(new { error = $"Device '{deviceId}' does not have an active SwitcherControl driver." });
        }

        if (driver is not ISwitcherControl switcher)
        {
            return Results.BadRequest(new { error = $"Device '{deviceId}' does not support SwitcherControl." });
        }

        var state = await switcher.GetStateAsync(cancellationToken).ConfigureAwait(false);
        return Results.Ok(state);
    }

    private static Task<IResult> SelectSwitcherPreviewAsync(
        string deviceId,
        SelectSwitcherSourceRequest request,
        IDeviceRepository deviceRepository,
        IDeviceRegistry deviceRegistry,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken) =>
        ExecuteSwitcherOperationAsync(
            deviceId,
            "SWITCHER_PREVIEW",
            $"preview={request.SourceIndex}",
            sw => sw.SelectPreviewAsync(request.SourceIndex, cancellationToken),
            deviceRepository,
            deviceRegistry,
            auditLogRepository,
            httpContext,
            timeProvider,
            cancellationToken);

    private static Task<IResult> SelectSwitcherProgramAsync(
        string deviceId,
        SelectSwitcherSourceRequest request,
        IDeviceRepository deviceRepository,
        IDeviceRegistry deviceRegistry,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken) =>
        ExecuteSwitcherOperationAsync(
            deviceId,
            "SWITCHER_PROGRAM",
            $"program={request.SourceIndex}",
            sw => sw.SelectProgramAsync(request.SourceIndex, cancellationToken),
            deviceRepository,
            deviceRegistry,
            auditLogRepository,
            httpContext,
            timeProvider,
            cancellationToken);

    private static Task<IResult> CutSwitcherAsync(
        string deviceId,
        IDeviceRepository deviceRepository,
        IDeviceRegistry deviceRegistry,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken) =>
        ExecuteSwitcherOperationAsync(
            deviceId,
            "SWITCHER_CUT",
            "cut",
            sw => sw.CutAsync(cancellationToken),
            deviceRepository,
            deviceRegistry,
            auditLogRepository,
            httpContext,
            timeProvider,
            cancellationToken);

    private static async Task<IResult> ExecuteSwitcherOperationAsync(
        string deviceId,
        string auditAction,
        string auditDetails,
        Func<ISwitcherControl, Task<SwitcherState>> operation,
        IDeviceRepository deviceRepository,
        IDeviceRegistry deviceRegistry,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var driver = deviceRegistry.GetDriver(deviceId);
        if (driver is null)
        {
            var persisted = await deviceRepository.GetByIdAsync(deviceId, cancellationToken).ConfigureAwait(false);
            return persisted is null
                ? Results.NotFound(new { error = $"Device '{deviceId}' was not found." })
                : Results.BadRequest(new { error = $"Device '{deviceId}' does not have an active SwitcherControl driver." });
        }

        if (driver is not ISwitcherControl switcher)
        {
            return Results.BadRequest(new { error = $"Device '{deviceId}' does not support SwitcherControl." });
        }

        try
        {
            var updated = await operation(switcher).ConfigureAwait(false);
            await AuditLogHelper.RecordAsync(
                    auditLogRepository, httpContext, timeProvider,
                    auditAction, deviceId,
                    $"{auditDetails} pgm={updated.ProgramSourceIndex} pvw={updated.PreviewSourceIndex}",
                    succeeded: true, cancellationToken)
                .ConfigureAwait(false);
            return Results.Ok(updated);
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

    private static async Task<IResult> ExecuteCommandAsync(
        string deviceId,
        ExecuteCommandRequest request,
        IDeviceRegistry deviceRegistry,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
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
        await AuditLogHelper.RecordAsync(
                auditLogRepository, httpContext, timeProvider,
                "COMMAND_EXECUTE", deviceId, $"action={request.Action} msg={result.Message}",
                succeeded: result.Succeeded, cancellationToken)
            .ConfigureAwait(false);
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

    private static readonly Regex TopologySlugRegex = new("^[a-zA-Z0-9_-]{1,64}$", RegexOptions.Compiled);

    private static async Task<IResult> GetTopologyAsync(
        ITopologyRepository topologyRepository,
        CancellationToken cancellationToken)
    {
        var layout = await topologyRepository.GetAsync(cancellationToken).ConfigureAwait(false);
        return Results.Ok(layout);
    }

    private static Task<IResult> SaveTopologyAsync(
        SaveTopologyRequest request,
        ITopologyRepository topologyRepository,
        IHubContext<MonitoringHub> hubContext,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken) =>
        SaveTopologyCoreAsync(
            "default",
            request,
            topologyRepository,
            hubContext,
            auditLogRepository,
            httpContext,
            timeProvider,
            cancellationToken);

    private static async Task<IResult> ListTopologiesAsync(
        ITopologyRepository topologyRepository,
        CancellationToken cancellationToken)
    {
        var summaries = await topologyRepository.ListAsync(cancellationToken).ConfigureAwait(false);
        return Results.Ok(summaries);
    }

    private static async Task<IResult> GetTopologyByIdAsync(
        string topologyId,
        ITopologyRepository topologyRepository,
        CancellationToken cancellationToken)
    {
        if (!TopologySlugRegex.IsMatch(topologyId))
        {
            return Results.BadRequest(new { error = "Topology id must match ^[a-zA-Z0-9_-]{1,64}$." });
        }

        if (string.Equals(topologyId, "default", StringComparison.Ordinal))
        {
            var defaultLayout = await topologyRepository.GetAsync(cancellationToken).ConfigureAwait(false);
            return Results.Ok(defaultLayout);
        }

        var layout = await topologyRepository.GetByIdAsync(topologyId, cancellationToken).ConfigureAwait(false);
        return layout is null
            ? Results.NotFound(new { error = $"Topology '{topologyId}' was not found." })
            : Results.Ok(layout);
    }

    private static async Task<IResult> GetTopologyHierarchyAsync(
        string topologyId,
        ITopologyRepository topologyRepository,
        CancellationToken cancellationToken)
    {
        if (!TopologySlugRegex.IsMatch(topologyId))
        {
            return Results.BadRequest(new { error = "Topology id must match ^[a-zA-Z0-9_-]{1,64}$." });
        }

        var layout = string.Equals(topologyId, "default", StringComparison.Ordinal)
            ? await topologyRepository.GetAsync(cancellationToken).ConfigureAwait(false)
            : await topologyRepository.GetByIdAsync(topologyId, cancellationToken).ConfigureAwait(false);

        if (layout is null)
        {
            return Results.NotFound(new { error = $"Topology '{topologyId}' was not found." });
        }

        var summaries = await topologyRepository.ListAsync(cancellationToken).ConfigureAwait(false);
        var breadcrumbs = TopologyHierarchy.BuildBreadcrumbs(layout.Id, summaries);
        var children = summaries
            .Where(s => string.Equals(s.ParentTopologyId, layout.Id, StringComparison.Ordinal))
            .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var childLayoutsById = new Dictionary<string, TopologyLayout>(StringComparer.Ordinal);
        foreach (var node in layout.Nodes)
        {
            if (node.Kind == TopologyNodeKind.Subsystem &&
                !string.IsNullOrWhiteSpace(node.ChildTopologyId) &&
                !childLayoutsById.ContainsKey(node.ChildTopologyId))
            {
                var child = await topologyRepository.GetByIdAsync(node.ChildTopologyId, cancellationToken)
                    .ConfigureAwait(false);
                if (child is not null)
                {
                    childLayoutsById[node.ChildTopologyId] = child;
                }
            }
        }

        var mismatches = TopologyHierarchy.ValidateBoundaries(layout, childLayoutsById);
        return Results.Ok(new TopologyHierarchyReport(layout.Id, breadcrumbs, children, mismatches));
    }

    private static Task<IResult> SaveTopologyByIdAsync(
        string topologyId,
        SaveTopologyRequest request,
        ITopologyRepository topologyRepository,
        IHubContext<MonitoringHub> hubContext,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        bool syncParent = false,
        CancellationToken cancellationToken = default) =>
        SaveTopologyCoreAsync(
            topologyId,
            request,
            topologyRepository,
            hubContext,
            auditLogRepository,
            httpContext,
            timeProvider,
            cancellationToken,
            syncParent);

    private static async Task<IResult> SaveTopologyCoreAsync(
        string topologyId,
        SaveTopologyRequest request,
        ITopologyRepository topologyRepository,
        IHubContext<MonitoringHub> hubContext,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken,
        bool syncParent = false)
    {
        if (!TopologySlugRegex.IsMatch(topologyId))
        {
            return Results.BadRequest(new { error = "Topology id must match ^[a-zA-Z0-9_-]{1,64}$." });
        }

        var nodes = request.Nodes ?? [];
        var edges = request.Edges ?? [];
        var seenNodeIds = new HashSet<string>(StringComparer.Ordinal);

        foreach (var node in nodes)
        {
            if (string.IsNullOrWhiteSpace(node.DeviceId))
            {
                return Results.BadRequest(new { error = "Every topology node must have a non-empty DeviceId." });
            }

            if (!seenNodeIds.Add(node.DeviceId))
            {
                return Results.BadRequest(new { error = $"Duplicate topology node DeviceId '{node.DeviceId}'." });
            }

            if (!double.IsFinite(node.X) || !double.IsFinite(node.Y))
            {
                return Results.BadRequest(new { error = $"Topology node '{node.DeviceId}' has non-finite coordinates." });
            }

            if (!string.IsNullOrWhiteSpace(node.ChildTopologyId) && !TopologySlugRegex.IsMatch(node.ChildTopologyId.Trim()))
            {
                return Results.BadRequest(new { error = $"Topology node '{node.DeviceId}' has invalid ChildTopologyId '{node.ChildTopologyId}'." });
            }
        }

        string? normalizedParentId = null;
        if (!string.IsNullOrWhiteSpace(request.ParentTopologyId))
        {
            normalizedParentId = request.ParentTopologyId.Trim();
            if (!TopologySlugRegex.IsMatch(normalizedParentId))
            {
                return Results.BadRequest(new { error = "ParentTopologyId must match ^[a-zA-Z0-9_-]{1,64}$." });
            }

            var existingSummaries = await topologyRepository.ListAsync(cancellationToken).ConfigureAwait(false);
            if (TopologyHierarchy.WouldCreateCycle(topologyId, normalizedParentId, existingSummaries))
            {
                return Results.BadRequest(new { error = $"Setting ParentTopologyId to '{normalizedParentId}' would create a hierarchy cycle." });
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

            if (edge.SourcePortIndex is < 0 || edge.TargetPortIndex is < 0)
            {
                return Results.BadRequest(new { error = $"Topology edge '{edge.Id}' has negative port index." });
            }
        }

        var resolvedName = string.IsNullOrWhiteSpace(request.Name)
            ? (string.Equals(topologyId, "default", StringComparison.Ordinal) ? "Default" : topologyId)
            : request.Name.Trim();

        var saved = await topologyRepository.SaveAsync(
                topologyId,
                new TopologyLayout(nodes, edges, timeProvider.GetUtcNow(), topologyId, resolvedName, request.Description, normalizedParentId, request.ViewLevel),
                cancellationToken)
            .ConfigureAwait(false);

        await AuditLogHelper.RecordAsync(
                auditLogRepository, httpContext, timeProvider,
                "TOPOLOGY_SAVE", topologyId, $"name={saved.Name} nodes={nodes.Count} edges={edges.Count}",
                succeeded: true, cancellationToken)
            .ConfigureAwait(false);

        await hubContext.Clients.All
            .SendAsync(
                MonitoringHubEvents.TopologyUpdated,
                new TopologyUpdatedNotification(saved.Id, saved.Name, Deleted: false, saved.UpdatedAt),
                cancellationToken)
            .ConfigureAwait(false);

        if (syncParent && !string.IsNullOrWhiteSpace(saved.ParentTopologyId))
        {
            var parentLayout = string.Equals(saved.ParentTopologyId, "default", StringComparison.Ordinal)
                ? await topologyRepository.GetAsync(cancellationToken).ConfigureAwait(false)
                : await topologyRepository.GetByIdAsync(saved.ParentTopologyId, cancellationToken).ConfigureAwait(false);

            if (parentLayout is not null)
            {
                var syncedParent = TopologyHierarchy.SyncParentForChild(parentLayout, saved) with
                {
                    UpdatedAt = timeProvider.GetUtcNow()
                };
                var savedParent = await topologyRepository
                    .SaveAsync(parentLayout.Id, syncedParent, cancellationToken)
                    .ConfigureAwait(false);

                await hubContext.Clients.All
                    .SendAsync(
                        MonitoringHubEvents.TopologyUpdated,
                        new TopologyUpdatedNotification(savedParent.Id, savedParent.Name, Deleted: false, savedParent.UpdatedAt),
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        return Results.Ok(saved);
    }

    private static async Task<IResult> DeleteTopologyByIdAsync(
        string topologyId,
        ITopologyRepository topologyRepository,
        IHubContext<MonitoringHub> hubContext,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TopologySlugRegex.IsMatch(topologyId))
        {
            return Results.BadRequest(new { error = "Topology id must match ^[a-zA-Z0-9_-]{1,64}$." });
        }

        if (string.Equals(topologyId, "default", StringComparison.Ordinal))
        {
            return Results.BadRequest(new { error = "The 'default' topology cannot be deleted." });
        }

        var deleted = await topologyRepository.DeleteAsync(topologyId, cancellationToken).ConfigureAwait(false);
        if (!deleted)
        {
            return Results.NotFound(new { error = $"Topology '{topologyId}' was not found." });
        }

        var now = timeProvider.GetUtcNow();
        await AuditLogHelper.RecordAsync(
                auditLogRepository, httpContext, timeProvider,
                "TOPOLOGY_DELETE", topologyId, "Deleted topology",
                succeeded: true, cancellationToken)
            .ConfigureAwait(false);

        await hubContext.Clients.All
            .SendAsync(
                MonitoringHubEvents.TopologyUpdated,
                new TopologyUpdatedNotification(topologyId, topologyId, Deleted: true, now),
                cancellationToken)
            .ConfigureAwait(false);

        return Results.NoContent();
    }

    private static async Task<IResult> GetTopologySignalsAsync(
        string topologyId,
        ITopologyRepository topologyRepository,
        IDeviceRegistry deviceRegistry,
        IMonitoringStateStore stateStore,
        IAlarmRepository alarmRepository,
        CancellationToken cancellationToken)
    {
        var layout = await LoadTopologyLayoutForSignalsAsync(topologyId, topologyRepository, cancellationToken)
            .ConfigureAwait(false);
        if (layout is null)
        {
            return Results.NotFound(new { error = $"Topology '{topologyId}' was not found." });
        }

        var (deviceStates, sourceEssences) = await BuildSignalResolutionContextAsync(
                deviceRegistry, stateStore, alarmRepository, cancellationToken)
            .ConfigureAwait(false);

        var edgeSignals = SignalEssenceResolver.ResolveEdgeSignals(layout, deviceStates, sourceEssences);
        return Results.Ok(edgeSignals);
    }

    private static async Task<IResult> GetTopologyDrcAsync(
        ITopologyRepository topologyRepository,
        IDeviceConfigurationRepository deviceConfigurationRepository,
        IDeviceCatalogProvider deviceCatalogProvider,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var summaries = await topologyRepository.ListAsync(cancellationToken).ConfigureAwait(false);
        var layouts = new List<TopologyLayout>(summaries.Count + 1);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        var defaultLayout = await topologyRepository.GetAsync(cancellationToken).ConfigureAwait(false);
        layouts.Add(defaultLayout);
        seen.Add(defaultLayout.Id ?? "default");

        foreach (var summary in summaries)
        {
            if (!seen.Add(summary.Id)) continue;
            var layout = await topologyRepository.GetByIdAsync(summary.Id, cancellationToken).ConfigureAwait(false);
            if (layout is not null)
            {
                layouts.Add(layout);
            }
        }

        var configs = await deviceConfigurationRepository.GetAllAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        var catalog = await deviceCatalogProvider.GetAllAsync(cancellationToken).ConfigureAwait(false);
        var catalogById = catalog.ToDictionary(b => b.Id, StringComparer.OrdinalIgnoreCase);
        var blueprintsByDevice = new Dictionary<string, DeviceBlueprint>(StringComparer.Ordinal);
        foreach (var cfg in configs)
        {
            if (!string.IsNullOrWhiteSpace(cfg.BlueprintId) &&
                catalogById.TryGetValue(cfg.BlueprintId, out var bp))
            {
                blueprintsByDevice[cfg.Id] = bp;
            }
        }

        var report = TopologyDrcAnalyzer.Analyze(layouts, blueprintsByDevice, timeProvider.GetUtcNow());
        return Results.Ok(report);
    }

    private static async Task<IResult> ProbeTopologyPointAsync(
        string topologyId,
        string? nodeId,
        int? portIndex,
        string? direction,
        string? level,
        ITopologyRepository topologyRepository,
        IDeviceRegistry deviceRegistry,
        IMonitoringStateStore stateStore,
        IAlarmRepository alarmRepository,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(nodeId))
        {
            return Results.BadRequest(new { error = "'nodeId' query parameter is required." });
        }

        var layout = await LoadTopologyLayoutForSignalsAsync(topologyId, topologyRepository, cancellationToken)
            .ConfigureAwait(false);
        if (layout is null)
        {
            return Results.NotFound(new { error = $"Topology '{topologyId}' was not found." });
        }

        var (deviceStates, sourceEssences) = await BuildSignalResolutionContextAsync(
                deviceRegistry, stateStore, alarmRepository, cancellationToken)
            .ConfigureAwait(false);

        var isOutput = string.Equals(direction, "out", StringComparison.OrdinalIgnoreCase);
        var result = SignalEssenceResolver.ProbePoint(
            layout,
            deviceStates,
            sourceEssences,
            nodeId.Trim(),
            portIndex,
            isOutputPort: isOutput,
            level: string.IsNullOrWhiteSpace(level) ? "Video" : level.Trim());

        return Results.Ok(result);
    }

    private static async Task<IResult> GetPortTelemetryAsync(
        string topologyId,
        string? nodeId,
        int? portIndex,
        string? direction,
        string? level,
        ITopologyRepository topologyRepository,
        IPortLabelRepository portLabelRepository,
        IDeviceRegistry deviceRegistry,
        IMonitoringStateStore stateStore,
        IAlarmRepository alarmRepository,
        IDeviceConfigurationRepository deviceConfigurationRepository,
        IDeviceCatalogProvider deviceCatalogProvider,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(nodeId))
        {
            return Results.BadRequest(new { error = "'nodeId' query parameter is required." });
        }

        if (!portIndex.HasValue || portIndex.Value < 0)
        {
            return Results.BadRequest(new { error = "'portIndex' query parameter must be a non-negative integer." });
        }

        RouterPortDirection parsedDirection;
        if (string.IsNullOrWhiteSpace(direction) ||
            string.Equals(direction, "in", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(direction, "input", StringComparison.OrdinalIgnoreCase))
        {
            parsedDirection = RouterPortDirection.Input;
        }
        else if (string.Equals(direction, "out", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(direction, "output", StringComparison.OrdinalIgnoreCase))
        {
            parsedDirection = RouterPortDirection.Output;
        }
        else
        {
            return Results.BadRequest(new { error = "'direction' must be 'in' or 'out'." });
        }

        var layout = await LoadTopologyLayoutForSignalsAsync(topologyId, topologyRepository, cancellationToken)
            .ConfigureAwait(false);
        if (layout is null)
        {
            return Results.NotFound(new { error = $"Topology '{topologyId}' was not found." });
        }

        var (deviceStates, sourceEssences) = await BuildSignalResolutionContextAsync(
                deviceRegistry,
                stateStore,
                alarmRepository,
                cancellationToken)
            .ConfigureAwait(false);

        var customLabels = await portLabelRepository.GetAllAsync(cancellationToken).ConfigureAwait(false);
        var nativePortsByDevice = new Dictionary<string, IReadOnlyList<RouterPort>>(StringComparer.Ordinal);
        var parametersByDevice = new Dictionary<string, IReadOnlyList<Parameter>>(StringComparer.Ordinal);
        var routerConfigsByDevice = new Dictionary<string, RouterConfigurationSnapshot>(StringComparer.Ordinal);

        foreach (var node in layout.Nodes)
        {
            if (!parametersByDevice.ContainsKey(node.DeviceId))
            {
                parametersByDevice[node.DeviceId] = stateStore.GetParameters(node.DeviceId);
            }
        }

        foreach (var driver in deviceRegistry.GetDrivers())
        {
            var id = driver.Device.Id;
            parametersByDevice[id] = stateStore.GetParameters(id);

            if (driver is IRouterControl routerControl)
            {
                try
                {
                    nativePortsByDevice[id] = await routerControl.GetPortsAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    nativePortsByDevice[id] = [];
                }
            }

            if (driver is IRouterConfigurationControl configControl)
            {
                try
                {
                    routerConfigsByDevice[id] = await configControl.GetConfigurationAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    var cachedCfg = stateStore.GetRouterConfiguration(id);
                    if (cachedCfg is not null)
                    {
                        routerConfigsByDevice[id] = cachedCfg;
                    }
                }
            }
        }

        var configs = await deviceConfigurationRepository.GetAllAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        var catalog = await deviceCatalogProvider.GetAllAsync(cancellationToken).ConfigureAwait(false);
        var catalogById = catalog.ToDictionary(b => b.Id, StringComparer.OrdinalIgnoreCase);
        var blueprintsByDevice = new Dictionary<string, DeviceBlueprint>(StringComparer.Ordinal);
        foreach (var cfg in configs)
        {
            if (!string.IsNullOrWhiteSpace(cfg.BlueprintId) &&
                catalogById.TryGetValue(cfg.BlueprintId, out var bp))
            {
                blueprintsByDevice[cfg.Id] = bp;
            }
        }

        var snapshot = PortTechnicalSnapshotBuilder.Build(
            layout,
            deviceStates,
            sourceEssences,
            customLabels,
            nativePortsByDevice,
            parametersByDevice,
            blueprintsByDevice,
            routerConfigsByDevice,
            nodeId.Trim(),
            portIndex.Value,
            parsedDirection,
            SignalLabelResolver.NormalizeLevel(level));

        return Results.Ok(snapshot);
    }

    private static async Task<IResult> SetDeviceSignalStateAsync(
        string deviceId,
        SetSignalStateRequest request,
        IDeviceRepository deviceRepository,
        IDeviceRegistry deviceRegistry,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var driver = deviceRegistry.GetDriver(deviceId);
        if (driver is null)
        {
            var persisted = await deviceRepository.GetByIdAsync(deviceId, cancellationToken).ConfigureAwait(false);
            return persisted is null
                ? Results.NotFound(new { error = $"Device '{deviceId}' was not found." })
                : Results.BadRequest(new { error = $"Device '{deviceId}' does not have an active SignalSourceProvider driver." });
        }

        if (driver is not ISignalSourceProvider sourceProvider)
        {
            return Results.BadRequest(new { error = $"Device '{deviceId}' does not support SignalSourceProvider." });
        }

        try
        {
            var updated = await sourceProvider.SetSimulatedSignalStateAsync(
                    request.PortIndex,
                    request.Presence,
                    request.SyncLocked,
                    cancellationToken)
                .ConfigureAwait(false);

            await AuditLogHelper.RecordAsync(
                    auditLogRepository, httpContext, timeProvider,
                    "SIGNAL_STATE_SET", deviceId,
                    $"port={request.PortIndex} presence={request.Presence} sync={request.SyncLocked}",
                    succeeded: true, cancellationToken)
                .ConfigureAwait(false);

            return Results.Ok(updated);
        }
        catch (ArgumentOutOfRangeException ex)
        {
            return Results.BadRequest(new { error = ex.Message });
        }
    }

    private static async Task<TopologyLayout?> LoadTopologyLayoutForSignalsAsync(
        string topologyId,
        ITopologyRepository topologyRepository,
        CancellationToken cancellationToken)
    {
        if (!TopologySlugRegex.IsMatch(topologyId))
        {
            return null;
        }

        var target = string.Equals(topologyId, "default", StringComparison.Ordinal)
            ? await topologyRepository.GetAsync(cancellationToken).ConfigureAwait(false)
            : await topologyRepository.GetByIdAsync(topologyId, cancellationToken).ConfigureAwait(false);

        if (target is null)
        {
            return null;
        }

        var summaries = await topologyRepository.ListAsync(cancellationToken).ConfigureAwait(false);
        var allLayouts = new List<TopologyLayout>(summaries.Count + 1) { target };
        foreach (var summary in summaries)
        {
            if (string.Equals(summary.Id, target.Id, StringComparison.Ordinal))
            {
                continue;
            }

            var other = await topologyRepository.GetByIdAsync(summary.Id, cancellationToken).ConfigureAwait(false);
            if (other is not null)
            {
                allLayouts.Add(other);
            }
        }

        return TopologyHierarchy.BuildStitchedLayout(target, allLayouts);
    }

    private static async Task<(Dictionary<string, SignalDeviceState> DeviceStates, Dictionary<(string DeviceId, int PortIndex), SignalEssence> SourceEssences)>
        BuildSignalResolutionContextAsync(
            IDeviceRegistry deviceRegistry,
            IMonitoringStateStore stateStore,
            IAlarmRepository alarmRepository,
            CancellationToken cancellationToken)
    {
        var activeAlarms = await alarmRepository.GetAllAsync(state: AlarmState.Active, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        var alarmsByDevice = activeAlarms
            .GroupBy(a => a.DeviceId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<Alarm>)g.ToArray(), StringComparer.Ordinal);

        var deviceStates = new Dictionary<string, SignalDeviceState>(StringComparer.Ordinal);
        var sourceEssences = new Dictionary<(string DeviceId, int PortIndex), SignalEssence>(stateStore.GetAllSignalEssences());

        foreach (var driver in deviceRegistry.GetDrivers())
        {
            var id = driver.Device.Id;
            IReadOnlyList<Crosspoint> crosspoints = [];
            if (driver is IRouterControl routerControl)
            {
                try
                {
                    crosspoints = await routerControl.GetCrosspointsAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    crosspoints = stateStore.GetCrosspoints(id);
                }
            }

            alarmsByDevice.TryGetValue(id, out var devAlarms);
            deviceStates[id] = new SignalDeviceState(
                id,
                driver.ConnectionState,
                devAlarms ?? [],
                crosspoints);

            if (driver is ISignalSourceProvider sourceProvider)
            {
                try
                {
                    var essences = await sourceProvider.GetOutputEssencesAsync(cancellationToken).ConfigureAwait(false);
                    foreach (var essence in essences)
                    {
                        sourceEssences[(id, essence.SourcePortIndex)] = essence;
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    // Fall back to cached essences.
                }
            }
        }

        return (deviceStates, sourceEssences);
    }

    private static async Task<IResult> GetDevicePortLabelsAsync(
        string deviceId,
        IPortLabelRepository portLabelRepository,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return Results.BadRequest(new { error = "'deviceId' is required." });
        }

        var labels = await portLabelRepository.GetByDeviceAsync(deviceId, cancellationToken).ConfigureAwait(false);
        return Results.Ok(labels);
    }

    private static async Task<IResult> UpsertDevicePortLabelAsync(
        string deviceId,
        UpsertPortLabelConfigRequest request,
        IPortLabelRepository portLabelRepository,
        IDeviceRegistry deviceRegistry,
        IEventBus eventBus,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return Results.BadRequest(new { error = "'deviceId' is required." });
        }

        if (request.PortIndex < 0)
        {
            return Results.BadRequest(new { error = "'portIndex' must be non-negative." });
        }

        if (request.FixedLabel is not null &&
            (request.FixedLabel.Contains('\r') || request.FixedLabel.Contains('\n')))
        {
            return Results.BadRequest(new { error = "'fixedLabel' cannot contain newline characters." });
        }

        var normalizedLevel = SignalLabelResolver.NormalizeLevel(request.Level);
        var cleanedLabel = string.IsNullOrWhiteSpace(request.FixedLabel) ? null : request.FixedLabel.Trim();
        var now = timeProvider.GetUtcNow();
        var config = new PortLabelConfig(
            DeviceId: deviceId,
            Direction: request.Direction,
            Level: normalizedLevel,
            PortIndex: request.PortIndex,
            FixedLabel: cleanedLabel,
            Mode: request.Mode,
            UpdatedAt: now);

        await portLabelRepository.UpsertAsync(config, cancellationToken).ConfigureAwait(false);

        if (request.SyncToHardware &&
            cleanedLabel is not null &&
            deviceRegistry.GetDriver(deviceId) is IRouterConfigurationControl configControl)
        {
            await configControl
                .SetPortLabelAsync(request.Direction, request.PortIndex, cleanedLabel, normalizedLevel, cancellationToken)
                .ConfigureAwait(false);
        }

        if (request.Direction == RouterPortDirection.Output &&
            cleanedLabel is not null &&
            deviceRegistry.GetDriver(deviceId) is ISignalSourceProvider signalSource)
        {
            try
            {
                await signalSource
                    .SetSignalNameAsync(request.PortIndex, cleanedLabel, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (ArgumentOutOfRangeException)
            {
                // Ignore if the port index does not exist on the signal source provider.
            }
        }

        await AuditLogHelper.RecordAsync(
                auditLogRepository,
                httpContext,
                timeProvider,
                action: "PORT_LABEL_UPDATED",
                targetId: deviceId,
                details: $"{request.Direction} {normalizedLevel} {request.PortIndex}: '{cleanedLabel ?? string.Empty}' ({request.Mode})",
                succeeded: true,
                cancellationToken)
            .ConfigureAwait(false);

        await eventBus.PublishAsync(new PortLabelChangedEvent(deviceId, config, now), cancellationToken).ConfigureAwait(false);
        return Results.Ok(config);
    }

    private static async Task<IResult> DeleteDevicePortLabelAsync(
        string deviceId,
        RouterPortDirection direction,
        int portIndex,
        string? level,
        IPortLabelRepository portLabelRepository,
        IEventBus eventBus,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return Results.BadRequest(new { error = "'deviceId' is required." });
        }

        if (portIndex < 0)
        {
            return Results.BadRequest(new { error = "'portIndex' must be non-negative." });
        }

        var normalizedLevel = SignalLabelResolver.NormalizeLevel(level);
        var deleted = await portLabelRepository
            .DeleteAsync(deviceId, direction, normalizedLevel, portIndex, cancellationToken)
            .ConfigureAwait(false);

        if (!deleted)
        {
            return Results.NotFound(new { error = "Port label configuration not found." });
        }

        var now = timeProvider.GetUtcNow();
        var deletedKey = $"{deviceId}|{direction}|{normalizedLevel.ToUpperInvariant()}|{portIndex}";

        await AuditLogHelper.RecordAsync(
                auditLogRepository,
                httpContext,
                timeProvider,
                action: "PORT_LABEL_DELETED",
                targetId: deviceId,
                details: deletedKey,
                succeeded: true,
                cancellationToken)
            .ConfigureAwait(false);

        await eventBus.PublishAsync(
                new PortLabelChangedEvent(deviceId, Config: null, now, DeletedKey: deletedKey),
                cancellationToken)
            .ConfigureAwait(false);

        return Results.NoContent();
    }

    private static async Task<IResult> GetTopologyLiveStateAsync(
        string? topologyId,
        IDeviceRegistry deviceRegistry,
        IMonitoringStateStore stateStore,
        ITopologyRepository topologyRepository,
        IPortLabelRepository portLabelRepository,
        IAlarmRepository alarmRepository,
        IDeviceConfigurationRepository deviceConfigurationRepository,
        IDeviceCatalogProvider deviceCatalogProvider,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var portsByDevice = new Dictionary<string, IReadOnlyList<RouterPort>>(StringComparer.Ordinal);
        var crosspointsByDevice = new Dictionary<string, IReadOnlyList<Crosspoint>>(StringComparer.Ordinal);
        var talliesByDevice = new Dictionary<string, IReadOnlyList<UmdUpdate>>(StringComparer.Ordinal);
        var parametersByDevice = new Dictionary<string, IReadOnlyList<Parameter>>(StringComparer.Ordinal);
        var routerConfigsByDevice = new Dictionary<string, RouterConfigurationSnapshot>(StringComparer.Ordinal);

        foreach (var driver in deviceRegistry.GetDrivers())
        {
            var deviceId = driver.Device.Id;
            parametersByDevice[deviceId] = stateStore.GetParameters(deviceId);

            if (driver is IRouterControl routerControl)
            {
                try
                {
                    portsByDevice[deviceId] = await routerControl.GetPortsAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    portsByDevice[deviceId] = [];
                }

                try
                {
                    crosspointsByDevice[deviceId] = await routerControl.GetCrosspointsAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    crosspointsByDevice[deviceId] = stateStore.GetCrosspoints(deviceId);
                }
            }

            if (driver is ITallyDisplay tallyDisplay)
            {
                try
                {
                    talliesByDevice[deviceId] = await tallyDisplay.GetDisplaysAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    talliesByDevice[deviceId] = [];
                }
            }

            if (driver is IRouterConfigurationControl configControl)
            {
                try
                {
                    routerConfigsByDevice[deviceId] = await configControl.GetConfigurationAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    var cachedConfig = stateStore.GetRouterConfiguration(deviceId);
                    if (cachedConfig is not null)
                    {
                        routerConfigsByDevice[deviceId] = cachedConfig;
                    }
                }
            }
        }

        IReadOnlyDictionary<string, IReadOnlyList<ResolvedPortLabel>> resolvedPortLabelsByDevice;
        IReadOnlyDictionary<string, IReadOnlyList<SignalEssence>> signalEssencesByDevice;
        try
        {
            var effectiveTopologyId = string.IsNullOrWhiteSpace(topologyId) ? "default" : topologyId.Trim();
            var layout = await LoadTopologyLayoutForSignalsAsync(effectiveTopologyId, topologyRepository, cancellationToken)
                .ConfigureAwait(false)
                ?? new TopologyLayout([], [], timeProvider.GetUtcNow(), Id: effectiveTopologyId);

            var customLabels = await portLabelRepository.GetAllAsync(cancellationToken).ConfigureAwait(false);
            var (deviceStates, sourceEssences) = await BuildSignalResolutionContextAsync(
                    deviceRegistry,
                    stateStore,
                    alarmRepository,
                    cancellationToken)
                .ConfigureAwait(false);

            signalEssencesByDevice = sourceEssences.Values
                .GroupBy(e => e.SourceDeviceId, StringComparer.Ordinal)
                .ToDictionary(
                    g => g.Key,
                    g => (IReadOnlyList<SignalEssence>)g.OrderBy(e => e.SourcePortIndex).ToArray(),
                    StringComparer.Ordinal);

            var configs = await deviceConfigurationRepository.GetAllAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            var catalog = await deviceCatalogProvider.GetAllAsync(cancellationToken).ConfigureAwait(false);
            var catalogById = catalog.ToDictionary(b => b.Id, StringComparer.OrdinalIgnoreCase);
            var blueprintsByDevice = new Dictionary<string, DeviceBlueprint>(StringComparer.Ordinal);
            foreach (var cfg in configs)
            {
                if (!string.IsNullOrWhiteSpace(cfg.BlueprintId) &&
                    catalogById.TryGetValue(cfg.BlueprintId, out var bp))
                {
                    blueprintsByDevice[cfg.Id] = bp;
                }
            }

            resolvedPortLabelsByDevice = SignalLabelResolver.ResolveTopologyPortLabels(
                layout,
                deviceStates,
                sourceEssences,
                customLabels,
                portsByDevice,
                blueprintsByDevice);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            resolvedPortLabelsByDevice = new Dictionary<string, IReadOnlyList<ResolvedPortLabel>>(StringComparer.Ordinal);
            signalEssencesByDevice = new Dictionary<string, IReadOnlyList<SignalEssence>>(StringComparer.Ordinal);
        }

        return Results.Ok(new TopologyLiveStateDto(
            portsByDevice,
            crosspointsByDevice,
            talliesByDevice,
            parametersByDevice,
            routerConfigsByDevice,
            resolvedPortLabelsByDevice,
            signalEssencesByDevice));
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
