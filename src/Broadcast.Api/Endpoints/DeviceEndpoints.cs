using Broadcast.Api.Models;
using Broadcast.Api.Security;
using Broadcast.Contracts;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;

namespace Broadcast.Api.Endpoints;

public static class DeviceEndpoints
{
    public static IEndpointRouteBuilder MapDeviceEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/devices", GetDevicesAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        api.MapGet("/devices/{deviceId}", GetDeviceByIdAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        api.MapPost("/devices", UpsertDeviceAsync).RequireAuthorization(BroadcastPolicies.Admin);
        api.MapDelete("/devices/{deviceId}", DeleteDeviceAsync).RequireAuthorization(BroadcastPolicies.Admin);

        api.MapGet("/devices/{deviceId}/tallies", GetTalliesAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        api.MapPost("/devices/{deviceId}/tallies", SendTallyAsync).RequireAuthorization(BroadcastPolicies.Operator);
        api.MapGet("/devices/{deviceId}/switcher", GetSwitcherStateAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        api.MapPost("/devices/{deviceId}/switcher/preview", SelectSwitcherPreviewAsync).RequireAuthorization(BroadcastPolicies.Operator);
        api.MapPost("/devices/{deviceId}/switcher/program", SelectSwitcherProgramAsync).RequireAuthorization(BroadcastPolicies.Operator);
        api.MapPost("/devices/{deviceId}/switcher/cut", CutSwitcherAsync).RequireAuthorization(BroadcastPolicies.Operator);
        api.MapPost("/devices/{deviceId}/commands", ExecuteCommandAsync).RequireAuthorization(BroadcastPolicies.Operator);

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
