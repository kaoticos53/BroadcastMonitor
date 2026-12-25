using Broadcast.Api.Models;
using Broadcast.Api.Security;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;

namespace Broadcast.Api.Endpoints;

public static class RoutingEndpoints
{
    public static IEndpointRouteBuilder MapRoutingEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");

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

        return app;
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
}
