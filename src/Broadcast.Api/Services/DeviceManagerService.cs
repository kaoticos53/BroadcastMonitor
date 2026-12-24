using System.Collections.Concurrent;
using System.Text.Json;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;
using Broadcast.Infrastructure.Runtime;

namespace Broadcast.Api.Services;

public sealed class DeviceManagerService(
    IServiceScopeFactory scopeFactory,
    IDriverFactory driverFactory,
    IDeviceRegistry deviceRegistry,
    ILogger<DeviceManagerService> logger,
    ISimulatorDaemonClient? simulatorDaemon = null,
    IDeviceCatalogProvider? catalogProvider = null,
    IEventBus? eventBus = null,
    TimeProvider? timeProvider = null) : BackgroundService, IDeviceManager
{
    private readonly SemaphoreSlim _operationLock = new(1, 1);
    private readonly ConcurrentDictionary<string, ManagedDevice> _managedDevices = new(StringComparer.Ordinal);
    private CancellationToken _hostStoppingToken = CancellationToken.None;

    public IReadOnlyCollection<string> GetSupportedDriverTypes() =>
        driverFactory.SupportedDriverTypes;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _hostStoppingToken = stoppingToken;

        try
        {
            IReadOnlyList<DeviceConfiguration> enabledConfigs;
            await using (var scope = scopeFactory.CreateAsyncScope())
            {
                var configRepo = scope.ServiceProvider.GetRequiredService<IDeviceConfigurationRepository>();
                enabledConfigs = await configRepo.GetAllAsync(enabledOnly: true, stoppingToken).ConfigureAwait(false);
            }

            foreach (var config in enabledConfigs)
            {
                if (stoppingToken.IsCancellationRequested)
                {
                    break;
                }

                try
                {
                    await StartOrReplaceDriverLockedAsync(config, enabledConfigs, stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    logger.LogError(
                        ex,
                        "Failed to auto-start configured device '{DeviceId}' ({DriverType}).",
                        config.Id,
                        config.DriverType);
                }
            }

            await Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal graceful shutdown.
        }
    }

    public async Task<DeviceConfiguration> UpsertAndApplyAsync(
        DeviceConfiguration configuration,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        ValidateConfiguration(configuration);

        IReadOnlyList<DeviceConfiguration> existingConfigs;
        await using (var scope = scopeFactory.CreateAsyncScope())
        {
            var configRepo = scope.ServiceProvider.GetRequiredService<IDeviceConfigurationRepository>();
            existingConfigs = await configRepo.GetAllAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        var normalized = NormalizeConfiguration(configuration, existingConfigs);

        // Pre-validate driver creation before persisting when enabled so invalid configs fail cleanly.
        IDeviceDriver? candidateDriver = null;
        if (normalized.Enabled)
        {
            candidateDriver = driverFactory.Create(normalized);
        }

        await _operationLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (normalized.Enabled &&
                normalized.Mode == DeviceOperationMode.Simulated &&
                SimulatedEndpointAllocator.SupportsProtocolSimulation(normalized.DriverType))
            {
                await EnsureDaemonInstanceSafeAsync(normalized, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await RemoveDaemonInstanceSafeAsync(normalized.Id, cancellationToken).ConfigureAwait(false);
            }

            await using (var scope = scopeFactory.CreateAsyncScope())
            {
                var configRepo = scope.ServiceProvider.GetRequiredService<IDeviceConfigurationRepository>();
                var deviceRepo = scope.ServiceProvider.GetRequiredService<IDeviceRepository>();

                await configRepo.UpsertAsync(normalized, cancellationToken).ConfigureAwait(false);

                var device = candidateDriver?.Device ?? BuildPlaceholderDevice(normalized);
                await deviceRepo.UpsertAsync(device, cancellationToken).ConfigureAwait(false);
            }

            await StopAndRemoveManagedAsync(normalized.Id).ConfigureAwait(false);

            if (normalized.Enabled && candidateDriver is not null)
            {
                IDeviceDriver? auxDriver = null;
                try
                {
                    auxDriver = driverFactory.CreateAuxiliarySnmpDriver(normalized);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Failed to create auxiliary SNMP driver for '{DeviceId}'.", normalized.Id);
                }

                RegisterAndLaunchDriver(normalized.Id, candidateDriver, _hostStoppingToken, auxDriver);
                candidateDriver = null;
            }

            return normalized;
        }
        finally
        {
            if (candidateDriver is not null)
            {
                await candidateDriver.DisposeAsync().ConfigureAwait(false);
            }

            _operationLock.Release();
        }
    }

    public async Task<DeviceConfiguration?> SwitchModeAsync(
        string deviceId,
        DeviceOperationMode targetMode,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);

        DeviceConfiguration? existing;
        await using (var scope = scopeFactory.CreateAsyncScope())
        {
            var configRepo = scope.ServiceProvider.GetRequiredService<IDeviceConfigurationRepository>();
            existing = await configRepo.GetByIdAsync(deviceId.Trim(), cancellationToken).ConfigureAwait(false);
        }

        if (existing is null)
        {
            return null;
        }

        if (targetMode == DeviceOperationMode.Real && string.IsNullOrWhiteSpace(existing.Host))
        {
            throw new ArgumentException($"Device '{existing.Id}' has no Real Host configured and cannot switch to Real mode.");
        }

        if (targetMode == DeviceOperationMode.Simulated &&
            !SimulatedEndpointAllocator.SupportsProtocolSimulation(existing.DriverType))
        {
            throw new NotSupportedException($"Driver '{existing.DriverType}' does not support sidecar protocol simulation.");
        }

        return await UpsertAndApplyAsync(existing with { Mode = targetMode }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> DeleteAndStopAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);

        await _operationLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await StopAndRemoveManagedAsync(deviceId).ConfigureAwait(false);
            await RemoveDaemonInstanceSafeAsync(deviceId, cancellationToken).ConfigureAwait(false);

            await using var scope = scopeFactory.CreateAsyncScope();
            var configRepo = scope.ServiceProvider.GetRequiredService<IDeviceConfigurationRepository>();
            var deviceRepo = scope.ServiceProvider.GetRequiredService<IDeviceRepository>();

            var deletedConfig = await configRepo.DeleteAsync(deviceId, cancellationToken).ConfigureAwait(false);
            var deletedDevice = await deviceRepo.DeleteAsync(deviceId, cancellationToken).ConfigureAwait(false);

            return deletedConfig || deletedDevice;
        }
        finally
        {
            _operationLock.Release();
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await _operationLock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            var ids = _managedDevices.Keys.ToArray();
            foreach (var id in ids)
            {
                await StopAndRemoveManagedAsync(id).ConfigureAwait(false);
            }
        }
        finally
        {
            _operationLock.Release();
        }

        await base.StopAsync(cancellationToken).ConfigureAwait(false);
    }

    public override void Dispose()
    {
        _operationLock.Dispose();
        base.Dispose();
    }

    private async Task StartOrReplaceDriverLockedAsync(
        DeviceConfiguration config,
        IReadOnlyList<DeviceConfiguration> allConfigs,
        CancellationToken stoppingToken)
    {
        await _operationLock.WaitAsync(stoppingToken).ConfigureAwait(false);
        try
        {
            var normalized = NormalizeConfiguration(config, allConfigs);
            if (normalized.Mode == DeviceOperationMode.Simulated &&
                SimulatedEndpointAllocator.SupportsProtocolSimulation(normalized.DriverType))
            {
                await EnsureDaemonInstanceSafeAsync(normalized, stoppingToken).ConfigureAwait(false);
            }

            var driver = driverFactory.Create(normalized);

            await using (var scope = scopeFactory.CreateAsyncScope())
            {
                var deviceRepo = scope.ServiceProvider.GetRequiredService<IDeviceRepository>();
                await deviceRepo.UpsertAsync(driver.Device, stoppingToken).ConfigureAwait(false);
            }

            IDeviceDriver? auxDriver = null;
            try
            {
                auxDriver = driverFactory.CreateAuxiliarySnmpDriver(normalized);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to create auxiliary SNMP driver for '{DeviceId}'.", normalized.Id);
            }

            await StopAndRemoveManagedAsync(normalized.Id).ConfigureAwait(false);
            RegisterAndLaunchDriver(normalized.Id, driver, stoppingToken, auxDriver);
        }
        finally
        {
            _operationLock.Release();
        }
    }

    private async Task EnsureDaemonInstanceSafeAsync(DeviceConfiguration config, CancellationToken cancellationToken)
    {
        if (simulatorDaemon is null)
        {
            return;
        }

        var protocol = SimulatedEndpointAllocator.MapDriverTypeToDaemonProtocol(config.DriverType);
        if (protocol is null)
        {
            return;
        }

        var bindHost = string.IsNullOrWhiteSpace(config.SimulatedHost)
            ? "127.0.10.1"
            : config.SimulatedHost.Trim();
        var port = config.SimulatedPort ?? SimulatedEndpointAllocator.GetDefaultSimulatedPort(config.DriverType);

        DeviceBlueprint? blueprint = null;
        if (!string.IsNullOrWhiteSpace(config.BlueprintId) && catalogProvider is not null)
        {
            try
            {
                blueprint = await catalogProvider.GetByIdAsync(config.BlueprintId, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                blueprint = null;
            }
        }

        var optionsJson = SimulatedEndpointAllocator.BuildSimulatorOptionsJson(config, blueprint);
        var result = await simulatorDaemon.EnsureInstanceAsync(
            new SimulatorProvisionRequest(config.Id, protocol, bindHost, port, optionsJson),
            cancellationToken).ConfigureAwait(false);

        if (!result.Ok)
        {
            if (result.DaemonOffline)
            {
                logger.LogWarning(
                    "Simulator daemon is offline; device '{DeviceId}' ({Protocol}) will attempt to connect to {Host}:{Port} once available.",
                    config.Id, protocol, bindHost, port);
            }
            else
            {
                logger.LogWarning(
                    "Failed to provision simulator instance for '{DeviceId}': {Error}",
                    config.Id, result.Error);
            }
        }
    }

    private async Task RemoveDaemonInstanceSafeAsync(string deviceId, CancellationToken cancellationToken)
    {
        if (simulatorDaemon is null)
        {
            return;
        }

        try
        {
            await simulatorDaemon.RemoveInstanceAsync(deviceId, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Ignoring daemon removal failure for '{DeviceId}'.", deviceId);
        }
    }

    private void RegisterAndLaunchDriver(
        string deviceId,
        IDeviceDriver driver,
        CancellationToken hostStoppingToken,
        IDeviceDriver? auxiliaryDriver = null)
    {
        deviceRegistry.Register(driver);

        var startCts = hostStoppingToken.CanBeCanceled
            ? CancellationTokenSource.CreateLinkedTokenSource(hostStoppingToken)
            : new CancellationTokenSource();

        var startTask = StartDriverSupervisedAsync(deviceId, driver, startCts.Token);
        CancellationTokenSource? auxCts = null;
        Task? auxTask = null;
        if (auxiliaryDriver is not null)
        {
            auxCts = hostStoppingToken.CanBeCanceled
                ? CancellationTokenSource.CreateLinkedTokenSource(hostStoppingToken)
                : new CancellationTokenSource();
            auxTask = StartAuxiliaryDriverAsync(deviceId, auxiliaryDriver, auxCts.Token);
        }

        _managedDevices[deviceId] = new ManagedDevice(driver, startCts, startTask, auxiliaryDriver, auxCts, auxTask);
    }

    private async Task StartAuxiliaryDriverAsync(string deviceId, IDeviceDriver auxDriver, CancellationToken cancellationToken)
    {
        try
        {
            await auxDriver.StartAsync(cancellationToken).ConfigureAwait(false);
            logger.LogInformation(
                "Started auxiliary SNMP driver for '{DeviceId}' -> {Endpoint}.",
                deviceId, auxDriver.Device.Endpoint);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Expected on stop/reload.
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Auxiliary SNMP driver for '{DeviceId}' failed to start.", deviceId);
        }
    }

    private async Task StartDriverSupervisedAsync(string deviceId, IDeviceDriver driver, CancellationToken cancellationToken)
    {
        try
        {
            await driver.StartAsync(cancellationToken).ConfigureAwait(false);
            if (driver.ConnectionState == ConnectionState.Connected)
            {
                await ClearStaleConnectionLostAlarmsAsync(deviceId, cancellationToken).ConfigureAwait(false);
            }
            logger.LogInformation("Started device driver '{DeviceId}' ({Protocol}) -> {Endpoint}.", deviceId, driver.Device.Protocol, driver.Device.Endpoint);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Expected on hot reload/disable/delete/shutdown.
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Device driver '{DeviceId}' failed to start.", deviceId);
        }
    }

    private async Task ClearStaleConnectionLostAlarmsAsync(string deviceId, CancellationToken cancellationToken)
    {
        try
        {
            var now = (timeProvider ?? TimeProvider.System).GetUtcNow();
            await using var scope = scopeFactory.CreateAsyncScope();
            var alarmRepo = scope.ServiceProvider.GetService<IAlarmRepository>();
            if (alarmRepo is null)
            {
                return;
            }

            var activeAlarms = await alarmRepo
                .GetAllAsync(deviceId: deviceId, state: AlarmState.Active, cancellationToken)
                .ConfigureAwait(false);

            foreach (var alarm in activeAlarms)
            {
                if (!string.Equals(alarm.Code, "CONNECTION_LOST", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var cleared = alarm.Clear(now);
                await alarmRepo.UpsertAsync(cleared, cancellationToken).ConfigureAwait(false);

                if (eventBus is not null)
                {
                    await eventBus
                        .PublishAsync(new AlarmClearedEvent(deviceId, cleared, now), cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Ignore cancellation on stop/shutdown.
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Failed to reconcile stale CONNECTION_LOST alarms for '{DeviceId}'.", deviceId);
        }
    }

    private async Task StopAndRemoveManagedAsync(string deviceId)
    {
        deviceRegistry.Unregister(deviceId);

        if (!_managedDevices.TryRemove(deviceId, out var managed))
        {
            return;
        }

        try
        {
            await managed.StartCts.CancelAsync().ConfigureAwait(false);
            try
            {
                await managed.StartTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected on cancellation.
            }

            await managed.Driver.DisposeAsync().ConfigureAwait(false);

            if (managed.AuxStartCts is not null)
            {
                await managed.AuxStartCts.CancelAsync().ConfigureAwait(false);
                if (managed.AuxStartTask is not null)
                {
                    try { await managed.AuxStartTask.ConfigureAwait(false); } catch (OperationCanceledException) { }
                }
            }
            if (managed.AuxiliaryDriver is not null)
            {
                await managed.AuxiliaryDriver.DisposeAsync().ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Error while stopping device driver '{DeviceId}'.", deviceId);
        }
        finally
        {
            managed.StartCts.Dispose();
            managed.AuxStartCts?.Dispose();
        }
    }

    private static DeviceConfiguration NormalizeConfiguration(
        DeviceConfiguration configuration,
        IReadOnlyList<DeviceConfiguration> existingConfigs)
    {
        var normalized = configuration with
        {
            Id = configuration.Id.Trim(),
            Name = configuration.Name.Trim(),
            DriverType = configuration.DriverType.Trim(),
            Host = configuration.Host?.Trim() ?? string.Empty,
            ProfilePath = string.IsNullOrWhiteSpace(configuration.ProfilePath) ? null : configuration.ProfilePath.Trim(),
            SettingsJson = string.IsNullOrWhiteSpace(configuration.SettingsJson) ? null : configuration.SettingsJson.Trim(),
            BlueprintId = string.IsNullOrWhiteSpace(configuration.BlueprintId) ? null : configuration.BlueprintId.Trim(),
            SimulatedHost = string.IsNullOrWhiteSpace(configuration.SimulatedHost) ? null : configuration.SimulatedHost.Trim(),
            SimulatorSettingsJson = string.IsNullOrWhiteSpace(configuration.SimulatorSettingsJson) ? null : configuration.SimulatorSettingsJson.Trim()
        };

        if (normalized.Mode == DeviceOperationMode.Simulated &&
            SimulatedEndpointAllocator.SupportsProtocolSimulation(normalized.DriverType))
        {
            var (simHost, simPort) = SimulatedEndpointAllocator.ResolveEndpoint(normalized, existingConfigs);
            normalized = normalized with { SimulatedHost = simHost, SimulatedPort = simPort };
        }

        return normalized;
    }

    private static void ValidateConfiguration(DeviceConfiguration config)
    {
        if (string.IsNullOrWhiteSpace(config.Id))
        {
            throw new ArgumentException("Device Id is required.", nameof(config));
        }

        if (string.IsNullOrWhiteSpace(config.Name))
        {
            throw new ArgumentException("Device Name is required.", nameof(config));
        }

        if (string.IsNullOrWhiteSpace(config.DriverType))
        {
            throw new ArgumentException("DriverType is required.", nameof(config));
        }

        var allowsEmptyRealHost =
            config.Mode == DeviceOperationMode.Simulated &&
            SimulatedEndpointAllocator.SupportsProtocolSimulation(config.DriverType);

        if (!allowsEmptyRealHost && string.IsNullOrWhiteSpace(config.Host))
        {
            throw new ArgumentException("Host is required.", nameof(config));
        }

        if (config.Port is < 0 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(config), config.Port, "Port must be between 0 and 65535.");
        }

        if (config.SimulatedPort is < 0 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(config), config.SimulatedPort, "SimulatedPort must be between 0 and 65535.");
        }

        if (!string.IsNullOrWhiteSpace(config.SettingsJson))
        {
            using var _ = JsonDocument.Parse(config.SettingsJson);
        }

        if (!string.IsNullOrWhiteSpace(config.SimulatorSettingsJson))
        {
            using var _ = JsonDocument.Parse(config.SimulatorSettingsJson);
        }
    }

    private static Device BuildPlaceholderDevice(DeviceConfiguration config)
    {
        var endpoint = config.Mode == DeviceOperationMode.Simulated && !string.IsNullOrWhiteSpace(config.SimulatedHost)
            ? $"{config.SimulatedHost}:{config.SimulatedPort ?? 0}"
            : $"{config.Host}:{config.Port}";

        return new Device(
            Id: config.Id,
            Name: config.Name,
            DeviceType: config.DriverType,
            Protocol: config.DriverType,
            Endpoint: endpoint,
            ConnectionState: ConnectionState.Disconnected,
            ProfileName: config.ProfilePath);
    }

    private sealed record ManagedDevice(
        IDeviceDriver Driver,
        CancellationTokenSource StartCts,
        Task StartTask,
        IDeviceDriver? AuxiliaryDriver = null,
        CancellationTokenSource? AuxStartCts = null,
        Task? AuxStartTask = null);
}
