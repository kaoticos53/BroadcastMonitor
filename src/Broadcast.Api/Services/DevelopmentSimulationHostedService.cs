using Broadcast.Contracts;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;
using Broadcast.Drivers.Simulation;

namespace Broadcast.Api.Services;

public sealed class DevelopmentSimulationHostedService(
    IServiceScopeFactory scopeFactory,
    IDeviceRegistry deviceRegistry,
    IEventBus eventBus,
    IPollingScheduler pollingScheduler,
    TimeProvider timeProvider,
    ILogger<DevelopmentSimulationHostedService> logger) : BackgroundService
{
    private readonly object _driversLock = new();
    private readonly List<IDeviceDriver> _drivers = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var routerDevice = new Device(
            Id: "sim-router-1",
            Name: "Demo Videohub 8x8",
            DeviceType: "VideoRouter",
            Protocol: "Simulated",
            Endpoint: "simulated://router-8x8",
            ConnectionState: ConnectionState.Disconnected,
            Metadata: new Dictionary<string, string> { ["mode"] = "development-demo" });

        var serverDevice = new Device(
            Id: "sim-server-1",
            Name: "Demo Playout Server",
            DeviceType: "BroadcastServer",
            Protocol: "Simulated",
            Endpoint: "simulated://playout-01",
            ConnectionState: ConnectionState.Disconnected,
            Metadata: new Dictionary<string, string> { ["mode"] = "development-demo" });

        var routerDriver = new SimulatedRouterDriver(routerDevice, eventBus, timeProvider);
        var serverDriver = new SimulatedTelemetryDriver(
            serverDevice,
            eventBus,
            pollingScheduler,
            timeProvider,
            pollInterval: TimeSpan.FromSeconds(3));

        lock (_driversLock)
        {
            _drivers.Add(routerDriver);
            _drivers.Add(serverDriver);
        }

        await using (var scope = scopeFactory.CreateAsyncScope())
        {
            var deviceRepository = scope.ServiceProvider.GetRequiredService<IDeviceRepository>();
            var configRepository = scope.ServiceProvider.GetRequiredService<IDeviceConfigurationRepository>();
            var portLabelRepository = scope.ServiceProvider.GetRequiredService<IPortLabelRepository>();

            // Clean up retired hardcoded demo source "sim-source-1" if not created by the user in Manage Devices.
            var managedSource = await configRepository.GetByIdAsync("sim-source-1", stoppingToken).ConfigureAwait(false);
            if (managedSource is null)
            {
                await deviceRepository.DeleteAsync("sim-source-1", stoppingToken).ConfigureAwait(false);
                var staleLabels = await portLabelRepository.GetByDeviceAsync("sim-source-1", stoppingToken).ConfigureAwait(false);
                foreach (var label in staleLabels)
                {
                    await portLabelRepository
                        .DeleteAsync("sim-source-1", label.Direction, label.Level, label.PortIndex, stoppingToken)
                        .ConfigureAwait(false);
                }
            }

            await deviceRepository.UpsertAsync(routerDevice, stoppingToken).ConfigureAwait(false);
            await deviceRepository.UpsertAsync(serverDevice, stoppingToken).ConfigureAwait(false);
        }

        deviceRegistry.Register(routerDriver);
        deviceRegistry.Register(serverDriver);

        await routerDriver.StartAsync(stoppingToken).ConfigureAwait(false);
        await serverDriver.StartAsync(stoppingToken).ConfigureAwait(false);

        logger.LogInformation(
            "Started development simulated devices: {RouterId}, {ServerId}.",
            routerDevice.Id,
            serverDevice.Id);

        try
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal graceful shutdown.
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        IDeviceDriver[] snapshot;
        lock (_driversLock)
        {
            snapshot = _drivers.ToArray();
            _drivers.Clear();
        }

        foreach (var driver in snapshot)
        {
            deviceRegistry.Unregister(driver.Device.Id);
            await driver.DisposeAsync().ConfigureAwait(false);
        }

        await base.StopAsync(cancellationToken).ConfigureAwait(false);
    }
}
