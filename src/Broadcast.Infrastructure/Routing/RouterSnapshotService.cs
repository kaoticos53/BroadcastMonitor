using Broadcast.Contracts;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;

namespace Broadcast.Infrastructure.Routing;

public sealed class RouterSnapshotService(
    IRouterSnapshotRepository repository,
    IDeviceRegistry deviceRegistry,
    TimeProvider? timeProvider = null) : IRouterSnapshotService
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public async Task<RouterSnapshot> CaptureAsync(
        string deviceId,
        string name,
        string? description = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var driver = deviceRegistry.GetDriver(deviceId)
            ?? throw new KeyNotFoundException($"Device '{deviceId}' was not found or is inactive.");

        if (driver is not IRouterControl router)
        {
            throw new InvalidOperationException($"Device '{deviceId}' does not support RouterControl.");
        }

        var ports = await router.GetPortsAsync(cancellationToken).ConfigureAwait(false);
        var xpts = await router.GetCrosspointsAsync(cancellationToken).ConfigureAwait(false);
        RouterConfigurationSnapshot? cfg = null;
        if (driver is IRouterConfigurationControl configControl)
        {
            cfg = await configControl.GetConfigurationAsync(cancellationToken).ConfigureAwait(false);
        }

        var snapshot = new RouterSnapshot(
            Id: $"snap-{Guid.NewGuid():N}",
            DeviceId: deviceId,
            Name: name.Trim(),
            Description: string.IsNullOrWhiteSpace(description) ? null : description.Trim(),
            CapturedAt: _timeProvider.GetUtcNow(),
            Ports: ports,
            Crosspoints: xpts,
            Configuration: cfg);

        return await repository.UpsertAsync(snapshot, cancellationToken).ConfigureAwait(false);
    }

    public async Task<RouterSnapshotDiff> DiffAsync(
        string deviceId,
        string snapshotId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(snapshotId);

        var driver = deviceRegistry.GetDriver(deviceId)
            ?? throw new KeyNotFoundException($"Device '{deviceId}' was not found or is inactive.");

        if (driver is not IRouterControl router)
        {
            throw new InvalidOperationException($"Device '{deviceId}' does not support RouterControl.");
        }

        var snapshot = await repository.GetByIdAsync(snapshotId, cancellationToken).ConfigureAwait(false);
        if (snapshot is null || !string.Equals(snapshot.DeviceId, deviceId, StringComparison.Ordinal))
        {
            throw new KeyNotFoundException($"Snapshot '{snapshotId}' was not found for device '{deviceId}'.");
        }

        var livePorts = await router.GetPortsAsync(cancellationToken).ConfigureAwait(false);
        var liveXpts = await router.GetCrosspointsAsync(cancellationToken).ConfigureAwait(false);
        RouterConfigurationSnapshot? liveCfg = null;
        if (driver is IRouterConfigurationControl configControl)
        {
            liveCfg = await configControl.GetConfigurationAsync(cancellationToken).ConfigureAwait(false);
        }

        return RouterSnapshotDiffCalculator.Calculate(snapshot, livePorts, liveXpts, liveCfg, _timeProvider.GetUtcNow());
    }

    public async Task<RouterRestoreResult> RestoreAsync(
        string deviceId,
        string snapshotId,
        RouterRestoreScope scope,
        bool forceUnlock = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(snapshotId);

        var driver = deviceRegistry.GetDriver(deviceId)
            ?? throw new KeyNotFoundException($"Device '{deviceId}' was not found or is inactive.");

        if (driver is not IRouterControl router)
        {
            throw new InvalidOperationException($"Device '{deviceId}' does not support RouterControl.");
        }

        var snapshot = await repository.GetByIdAsync(snapshotId, cancellationToken).ConfigureAwait(false);
        if (snapshot is null || !string.Equals(snapshot.DeviceId, deviceId, StringComparison.Ordinal))
        {
            throw new KeyNotFoundException($"Snapshot '{snapshotId}' was not found for device '{deviceId}'.");
        }

        var configControl = driver as IRouterConfigurationControl;
        var lockControl = driver as IRouterLockControl;

        var livePorts = await router.GetPortsAsync(cancellationToken).ConfigureAwait(false);
        var liveXpts = await router.GetCrosspointsAsync(cancellationToken).ConfigureAwait(false);
        var liveCfg = configControl is not null
            ? await configControl.GetConfigurationAsync(cancellationToken).ConfigureAwait(false)
            : null;

        var applied = 0;
        var failed = 0;
        var messages = new List<string>();

        // 1. Labels
        if (scope.HasFlag(RouterRestoreScope.Labels) && configControl is not null)
        {
            var livePortMap = livePorts.ToDictionary(p => (p.Direction, Level: NormalizeLevel(p.Level), p.Index));
            foreach (var expPort in snapshot.Ports)
            {
                var level = NormalizeLevel(expPort.Level);
                if (livePortMap.TryGetValue((expPort.Direction, level, expPort.Index), out var actPort) &&
                    string.Equals(actPort.Label, expPort.Label, StringComparison.Ordinal))
                {
                    continue;
                }

                try
                {
                    await configControl.SetPortLabelAsync(expPort.Direction, expPort.Index, expPort.Label, level, cancellationToken)
                        .ConfigureAwait(false);
                    applied++;
                }
                catch (Exception ex)
                {
                    failed++;
                    messages.Add($"Label {expPort.Direction}:{level}:{expPort.Index} failed: {ex.Message}");
                }
            }
        }

        // 2. TakeMode
        if (scope.HasFlag(RouterRestoreScope.TakeMode) && configControl is not null && snapshot.Configuration is not null)
        {
            if (liveCfg is null || liveCfg.TakeMode != snapshot.Configuration.TakeMode)
            {
                try
                {
                    await configControl.SetTakeModeAsync(snapshot.Configuration.TakeMode, null, cancellationToken)
                        .ConfigureAwait(false);
                    applied++;
                }
                catch (Exception ex)
                {
                    failed++;
                    messages.Add($"Global TakeMode failed: {ex.Message}");
                }
            }

            foreach (var (idx, expMode) in snapshot.Configuration.OutputTakeModes)
            {
                if (liveCfg is not null &&
                    liveCfg.OutputTakeModes.TryGetValue(idx, out var actMode) &&
                    actMode == expMode)
                {
                    continue;
                }

                try
                {
                    await configControl.SetTakeModeAsync(expMode, idx, cancellationToken).ConfigureAwait(false);
                    applied++;
                }
                catch (Exception ex)
                {
                    failed++;
                    messages.Add($"Output {idx} TakeMode failed: {ex.Message}");
                }
            }
        }

        // 3. Serial Directions
        if (scope.HasFlag(RouterRestoreScope.SerialDirections) && configControl is not null && snapshot.Configuration is not null)
        {
            foreach (var (idx, expDir) in snapshot.Configuration.SerialPortDirections)
            {
                if (liveCfg is not null &&
                    liveCfg.SerialPortDirections.TryGetValue(idx, out var actDir) &&
                    actDir == expDir)
                {
                    continue;
                }

                try
                {
                    await configControl.SetSerialPortDirectionAsync(idx, expDir, cancellationToken).ConfigureAwait(false);
                    applied++;
                }
                catch (Exception ex)
                {
                    failed++;
                    messages.Add($"Serial {idx} direction failed: {ex.Message}");
                }
            }
        }

        // 4. Crosspoints (BEFORE locks so restored locks do not block takes)
        var liveXptMap = liveXpts.ToDictionary(c => (Level: NormalizeLevel(c.Level), c.DestinationIndex));
        if (scope.HasFlag(RouterRestoreScope.Crosspoints))
        {
            foreach (var expXpt in snapshot.Crosspoints)
            {
                var level = NormalizeLevel(expXpt.Level);
                var hasLive = liveXptMap.TryGetValue((level, expXpt.DestinationIndex), out var actXpt);
                if (hasLive && actXpt!.SourceIndex == expXpt.SourceIndex)
                {
                    continue;
                }

                try
                {
                    if (forceUnlock && lockControl is not null && hasLive && actXpt!.IsLocked)
                    {
                        await lockControl.SetOutputLockAsync(expXpt.DestinationIndex, false, level, forceUnlock: true, cancellationToken)
                            .ConfigureAwait(false);
                    }

                    await router.TakeAsync(expXpt.DestinationIndex, expXpt.SourceIndex, level, cancellationToken)
                        .ConfigureAwait(false);
                    applied++;
                }
                catch (Exception ex)
                {
                    failed++;
                    messages.Add($"Crosspoint {level}:{expXpt.DestinationIndex} failed: {ex.Message}");
                }
            }
        }

        // 5. Locks
        if (scope.HasFlag(RouterRestoreScope.Locks) && lockControl is not null)
        {
            var refreshedXpts = await router.GetCrosspointsAsync(cancellationToken).ConfigureAwait(false);
            var refreshedMap = refreshedXpts.ToDictionary(c => (Level: NormalizeLevel(c.Level), c.DestinationIndex));

            foreach (var expXpt in snapshot.Crosspoints)
            {
                var level = NormalizeLevel(expXpt.Level);
                var hasLive = refreshedMap.TryGetValue((level, expXpt.DestinationIndex), out var actXpt);
                if (hasLive && actXpt!.IsLocked == expXpt.IsLocked)
                {
                    continue;
                }

                try
                {
                    await lockControl.SetOutputLockAsync(
                            expXpt.DestinationIndex,
                            expXpt.IsLocked,
                            level,
                            forceUnlock: forceUnlock && !expXpt.IsLocked,
                            cancellationToken)
                        .ConfigureAwait(false);
                    applied++;
                }
                catch (Exception ex)
                {
                    failed++;
                    messages.Add($"Lock {level}:{expXpt.DestinationIndex} failed: {ex.Message}");
                }
            }
        }

        return new RouterRestoreResult(
            SnapshotId: snapshot.Id,
            DeviceId: deviceId,
            Scope: scope,
            Succeeded: failed == 0,
            AppliedCount: applied,
            FailedCount: failed,
            Messages: messages,
            RestoredAt: _timeProvider.GetUtcNow());
    }

    private static string NormalizeLevel(string? level) =>
        string.IsNullOrWhiteSpace(level) ? "Video" : level.Trim();
}
