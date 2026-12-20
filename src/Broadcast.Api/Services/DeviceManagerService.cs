using System.Collections.Concurrent;
using System.Text.Json;
using Broadcast.Contracts;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;

namespace Broadcast.Api.Services;

public sealed class DeviceManagerService(
    IServiceScopeFactory scopeFactory,
    IDriverFactory driverFactory,
    IDeviceRegistry deviceRegistry,
    ILogger<DeviceManagerService> logger) : BackgroundService, IDeviceManager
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
                    await StartOrReplaceDriverLockedAsync(config, stoppingToken).ConfigureAwait(false);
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

        var normalized = configuration with
        {
            Id = configuration.Id.Trim(),
            Name = configuration.Name.Trim(),
            DriverType = configuration.DriverType.Trim(),
            Host = configuration.Host.Trim(),
            ProfilePath = string.IsNullOrWhiteSpace(configuration.ProfilePath) ? null : configuration.ProfilePath.Trim(),
            SettingsJson = string.IsNullOrWhiteSpace(configuration.SettingsJson) ? null : configuration.SettingsJson.Trim()
        };

        // Pre-validate driver creation before persisting when enabled so invalid configs fail cleanly.
        IDeviceDriver? candidateDriver = null;
        if (normalized.Enabled)
        {
            candidateDriver = driverFactory.Create(normalized);
        }

        await _operationLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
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
                RegisterAndLaunchDriver(normalized.Id, candidateDriver, _hostStoppingToken);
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

    public async Task<bool> DeleteAndStopAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);

        await _operationLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await StopAndRemoveManagedAsync(deviceId).ConfigureAwait(false);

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

    private async Task StartOrReplaceDriverLockedAsync(DeviceConfiguration config, CancellationToken stoppingToken)
    {
        await _operationLock.WaitAsync(stoppingToken).ConfigureAwait(false);
        try
        {
            var driver = driverFactory.Create(config);

            await using (var scope = scopeFactory.CreateAsyncScope())
            {
                var deviceRepo = scope.ServiceProvider.GetRequiredService<IDeviceRepository>();
                await deviceRepo.UpsertAsync(driver.Device, stoppingToken).ConfigureAwait(false);
            }

            await StopAndRemoveManagedAsync(config.Id).ConfigureAwait(false);
            RegisterAndLaunchDriver(config.Id, driver, stoppingToken);
        }
        finally
        {
            _operationLock.Release();
        }
    }

    private void RegisterAndLaunchDriver(string deviceId, IDeviceDriver driver, CancellationToken hostStoppingToken)
    {
        deviceRegistry.Register(driver);

        var startCts = hostStoppingToken.CanBeCanceled
            ? CancellationTokenSource.CreateLinkedTokenSource(hostStoppingToken)
            : new CancellationTokenSource();

        var startTask = StartDriverSupervisedAsync(deviceId, driver, startCts.Token);
        _managedDevices[deviceId] = new ManagedDevice(driver, startCts, startTask);
    }

    private async Task StartDriverSupervisedAsync(string deviceId, IDeviceDriver driver, CancellationToken cancellationToken)
    {
        try
        {
            await driver.StartAsync(cancellationToken).ConfigureAwait(false);
            logger.LogInformation("Started device driver '{DeviceId}' ({Protocol}).", deviceId, driver.Device.Protocol);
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
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Error while stopping device driver '{DeviceId}'.", deviceId);
        }
        finally
        {
            managed.StartCts.Dispose();
        }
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

        if (string.IsNullOrWhiteSpace(config.Host))
        {
            throw new ArgumentException("Host is required.", nameof(config));
        }

        if (config.Port is < 0 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(config), config.Port, "Port must be between 0 and 65535.");
        }

        if (!string.IsNullOrWhiteSpace(config.SettingsJson))
        {
            using var _ = JsonDocument.Parse(config.SettingsJson);
        }
    }

    private static Device BuildPlaceholderDevice(DeviceConfiguration config) =>
        new(
            Id: config.Id,
            Name: config.Name,
            DeviceType: config.DriverType,
            Protocol: config.DriverType,
            Endpoint: $"{config.Host}:{config.Port}",
            ConnectionState: ConnectionState.Disconnected,
            ProfileName: config.ProfilePath);

    private sealed record ManagedDevice(
        IDeviceDriver Driver,
        CancellationTokenSource StartCts,
        Task StartTask);
}
