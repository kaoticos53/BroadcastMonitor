using Broadcast.Api.Models;
using Broadcast.Api.Security;
using Broadcast.Contracts;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;

namespace Broadcast.Api.Endpoints;

public static class TopologySignalsEndpoints
{
    public static IEndpointRouteBuilder MapTopologySignalsEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/topology/live-state", GetTopologyLiveStateAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        api.MapGet("/topology/{topologyId}/signals", GetTopologySignalsAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        api.MapGet("/topology/{topologyId}/probe", ProbeTopologyPointAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        api.MapGet("/topology/{topologyId}/port-telemetry", GetPortTelemetryAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        api.MapPost("/devices/{deviceId}/signal-state", SetDeviceSignalStateAsync).RequireAuthorization(BroadcastPolicies.Operator);

        return app;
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
        if (!TopologyEndpoints.TopologySlugRegex.IsMatch(topologyId))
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
}
