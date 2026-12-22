using Broadcast.Contracts;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;

namespace Broadcast.Infrastructure.Routing;

public sealed class TieLineRoutingService(
    ITopologyRepository topologyRepository,
    IDeviceRegistry deviceRegistry,
    IMonitoringStateStore stateStore,
    TimeProvider? timeProvider = null) : ITieLineRoutingService
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public async Task<TieLineRoutePlan> PlanRouteAsync(
        TieLineRouteRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var (layout, crosspointsByDevice, portsByDevice) = await BuildContextAsync(request.TopologyId, cancellationToken)
            .ConfigureAwait(false);

        if (layout is null)
        {
            return new TieLineRoutePlan(false, [], $"Topology '{request.TopologyId}' was not found.");
        }

        return TieLinePathResolver.Resolve(layout, crosspointsByDevice, portsByDevice, request);
    }

    public async Task<TieLineExecutionResult> ExecuteRouteAsync(
        TieLineRouteRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var (layout, crosspointsByDevice, portsByDevice) = await BuildContextAsync(request.TopologyId, cancellationToken)
            .ConfigureAwait(false);

        if (layout is null)
        {
            return new TieLineExecutionResult(false, false, [], _timeProvider.GetUtcNow(), $"Topology '{request.TopologyId}' was not found.");
        }

        var plan = TieLinePathResolver.Resolve(layout, crosspointsByDevice, portsByDevice, request);
        if (!plan.Succeeded)
        {
            return new TieLineExecutionResult(false, false, [], _timeProvider.GetUtcNow(), plan.Error);
        }

        var hopResults = new List<TieLineHopExecutionResult>(plan.Hops.Count);
        var appliedForRollback = new List<(IRouterControl Router, TieLineHopCommand Hop, int? PreviousSource)>();

        foreach (var hop in plan.Hops)
        {
            var driver = deviceRegistry.GetDriver(hop.DeviceId);
            if (driver is not IRouterControl router)
            {
                var err = $"Device '{hop.DeviceId}' does not have an active RouterControl driver.";
                hopResults.Add(new TieLineHopExecutionResult(hop.DeviceId, hop.SourcePortIndex, hop.DestinationPortIndex, hop.Level, false, null, err));
                var rolledBack = await RollbackAsync(appliedForRollback, cancellationToken).ConfigureAwait(false);
                return new TieLineExecutionResult(false, rolledBack, hopResults, _timeProvider.GetUtcNow(), err);
            }

            int? previousSource = null;
            if (crosspointsByDevice.TryGetValue(hop.DeviceId, out var devXpts))
            {
                previousSource = devXpts.FirstOrDefault(c =>
                    c.DestinationIndex == hop.DestinationPortIndex &&
                    string.Equals(c.Level, hop.Level, StringComparison.OrdinalIgnoreCase))?.SourceIndex;
            }

            try
            {
                await router.TakeAsync(hop.DestinationPortIndex, hop.SourcePortIndex, hop.Level, cancellationToken)
                    .ConfigureAwait(false);
                appliedForRollback.Add((router, hop, previousSource));
                hopResults.Add(new TieLineHopExecutionResult(hop.DeviceId, hop.SourcePortIndex, hop.DestinationPortIndex, hop.Level, true, previousSource));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                hopResults.Add(new TieLineHopExecutionResult(hop.DeviceId, hop.SourcePortIndex, hop.DestinationPortIndex, hop.Level, false, previousSource, ex.Message));
                var rolledBack = await RollbackAsync(appliedForRollback, cancellationToken).ConfigureAwait(false);
                return new TieLineExecutionResult(false, rolledBack, hopResults, _timeProvider.GetUtcNow(), ex.Message);
            }
        }

        return new TieLineExecutionResult(true, false, hopResults, _timeProvider.GetUtcNow());
    }

    private async Task<bool> RollbackAsync(
        List<(IRouterControl Router, TieLineHopCommand Hop, int? PreviousSource)> applied,
        CancellationToken cancellationToken)
    {
        if (applied.Count == 0)
        {
            return false;
        }

        var anyRestored = false;
        for (var i = applied.Count - 1; i >= 0; i--)
        {
            var (router, hop, previousSource) = applied[i];
            if (!previousSource.HasValue)
            {
                continue;
            }

            try
            {
                await router.TakeAsync(hop.DestinationPortIndex, previousSource.Value, hop.Level, cancellationToken)
                    .ConfigureAwait(false);
                anyRestored = true;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // Best-effort rollback.
            }
        }

        return anyRestored;
    }

    private async Task<(TopologyLayout? Layout, Dictionary<string, IReadOnlyList<Crosspoint>> Crosspoints, Dictionary<string, IReadOnlyList<RouterPort>> Ports)>
        BuildContextAsync(string topologyId, CancellationToken cancellationToken)
    {
        var id = string.IsNullOrWhiteSpace(topologyId) ? "default" : topologyId.Trim();
        var layout = string.Equals(id, "default", StringComparison.Ordinal)
            ? await topologyRepository.GetAsync(cancellationToken).ConfigureAwait(false)
            : await topologyRepository.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);

        var crosspoints = new Dictionary<string, IReadOnlyList<Crosspoint>>(StringComparer.Ordinal);
        var ports = new Dictionary<string, IReadOnlyList<RouterPort>>(StringComparer.Ordinal);

        foreach (var driver in deviceRegistry.GetDrivers())
        {
            if (driver is not IRouterControl router)
            {
                continue;
            }

            try
            {
                crosspoints[driver.Device.Id] = await router.GetCrosspointsAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                crosspoints[driver.Device.Id] = stateStore.GetCrosspoints(driver.Device.Id);
            }

            try
            {
                ports[driver.Device.Id] = await router.GetPortsAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                ports[driver.Device.Id] = [];
            }
        }

        return (layout, crosspoints, ports);
    }
}
