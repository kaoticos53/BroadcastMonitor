using Broadcast.Contracts;
using Broadcast.Core;
using Broadcast.Infrastructure.Catalog;
using Broadcast.Infrastructure.Messaging;
using Broadcast.Infrastructure.Profiles;
using Broadcast.Infrastructure.Runtime;
using Broadcast.Infrastructure.Scheduling;

namespace Broadcast.Tests;

public sealed class SimulatedVideohubBlueprintTests
{
    private static string FindCatalogDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "catalog");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate catalog directory.");
    }

    private static DriverFactory CreateFactory(InMemoryEventBus eventBus, PollingScheduler scheduler) =>
        new(
            eventBus,
            scheduler,
            new SnmpProfileLoader(),
            new DriverFactoryOptions(Path.GetTempPath()),
            catalogOptions: new DeviceCatalogOptions(FindCatalogDirectory()));

    [Fact]
    public async Task DriverFactory_SimulatedRouter_WithVideohub40x40Blueprint_CreatesFull40x40SimulatedVideohub()
    {
        using var eventBus = new InMemoryEventBus();
        await using var scheduler = new PollingScheduler();
        var factory = CreateFactory(eventBus, scheduler);

        await using var driver = factory.Create(new DeviceConfiguration(
            Id: "matriz-1",
            Name: "Blackmagic Videohub 40x40 12G",
            DriverType: "SimulatedRouter",
            Host: "simulated",
            Port: 0,
            Enabled: true,
            BlueprintId: "bmd-videohub-40x40-12g"));

        await driver.StartAsync();

        Assert.True(driver is IRouterControl);
        Assert.True(driver is IRouterLockControl);
        Assert.True(driver is IRouterConfigurationControl);
        Assert.True(driver is ITelemetryProvider);

        var router = (IRouterControl)driver;
        var configCtrl = (IRouterConfigurationControl)driver;
        var ports = await router.GetPortsAsync();

        Assert.Equal(40, ports.Count(p => p.Direction == RouterPortDirection.Input && p.Level == "Video"));
        Assert.Equal(40, ports.Count(p => p.Direction == RouterPortDirection.Output && p.Level == "Video"));
        Assert.Equal(0, ports.Count(p => p.Direction == RouterPortDirection.Input && p.Level == "Serial"));
        Assert.Equal(1, ports.Count(p => p.Direction == RouterPortDirection.Output && p.Level == "Serial"));

        var cfg = await configCtrl.GetConfigurationAsync();
        Assert.Equal("Blackmagic Videohub 40x40 12G", cfg.ModelName);
        Assert.True(cfg.InitialDumpCompleted);

        var routed = await router.RouteAsync(39, 38, "Video");
        Assert.Equal(38, routed.SourceIndex);

        await configCtrl.SetPortLabelAsync(RouterPortDirection.Input, 0, "CAM UHD 1", "Video");
        Assert.Contains(await router.GetPortsAsync(), p => p.Direction == RouterPortDirection.Input && p.Index == 0 && p.Label == "CAM UHD 1");

        var updatedTake = await configCtrl.SetTakeModeAsync(true);
        Assert.True(updatedTake.TakeMode);

        var updatedSerial = await configCtrl.SetSerialPortDirectionAsync(0, SerialPortDirection.Control);
        Assert.Equal(SerialPortDirection.Control, updatedSerial.SerialPortDirections[0]);
    }

    [Fact]
    public async Task DriverFactory_SimulatedRouter_WithUniversal72Blueprint_IncludesBncOpticalMonitoringAnd4SerialPorts()
    {
        using var eventBus = new InMemoryEventBus();
        await using var scheduler = new PollingScheduler();
        var factory = CreateFactory(eventBus, scheduler);

        await using var driver = factory.Create(new DeviceConfiguration(
            Id: "uvh-72",
            Name: "Universal Videohub 72",
            DriverType: "SimulatedRouter",
            Host: "simulated",
            Port: 0,
            Enabled: true,
            BlueprintId: "bmd-universal-videohub-72"));

        await driver.StartAsync();

        var router = (IRouterControl)driver;
        var configCtrl = (IRouterConfigurationControl)driver;
        var ports = await router.GetPortsAsync();

        Assert.Equal(72, ports.Count(p => p.Direction == RouterPortDirection.Input && p.Level == "Video"));
        Assert.Equal(72, ports.Count(p => p.Direction == RouterPortDirection.Output && p.Level == "Video"));
        Assert.Equal(2, ports.Count(p => p.Direction == RouterPortDirection.Output && p.Level == "Monitoring"));
        Assert.Equal(0, ports.Count(p => p.Direction == RouterPortDirection.Input && p.Level == "Serial"));
        Assert.Equal(4, ports.Count(p => p.Direction == RouterPortDirection.Output && p.Level == "Serial"));

        var cfg = await configCtrl.GetConfigurationAsync();
        Assert.Equal(36, cfg.VideoInputStatuses.Values.Count(s => s == PortHardwareStatus.Bnc));
        Assert.Equal(36, cfg.VideoInputStatuses.Values.Count(s => s == PortHardwareStatus.Optical));

        var monRoute = await router.RouteAsync(1, 50, "Monitoring");
        Assert.Equal(50, monRoute.SourceIndex);
    }

    [Fact]
    public async Task DriverFactory_SimulatedRouter_WithCustomSettingsJson_RespectsInputAndOutputCounts()
    {
        using var eventBus = new InMemoryEventBus();
        await using var scheduler = new PollingScheduler();
        var factory = CreateFactory(eventBus, scheduler);

        await using var driver = factory.Create(new DeviceConfiguration(
            Id: "sim-16x12",
            Name: "Custom 16x12",
            DriverType: "SimulatedRouter",
            Host: "simulated",
            Port: 0,
            Enabled: true,
            SettingsJson: "{\"inputCount\":16,\"outputCount\":12}"));

        await driver.StartAsync();

        var capabilities = InMemoryDeviceRegistry.ResolveCapabilities(driver);
        Assert.Equal(["RouterControl", "RouterLockControl"], capabilities);

        var ports = await ((IRouterControl)driver).GetPortsAsync();
        Assert.Equal(16, ports.Count(p => p.Direction == RouterPortDirection.Input));
        Assert.Equal(12, ports.Count(p => p.Direction == RouterPortDirection.Output));
    }

    [Fact]
    public async Task DriverFactory_SimulatedRouter_WithoutBlueprintOrCounts_PreservesDefault8x8()
    {
        using var eventBus = new InMemoryEventBus();
        await using var scheduler = new PollingScheduler();
        var factory = CreateFactory(eventBus, scheduler);

        await using var driver = factory.Create(new DeviceConfiguration(
            Id: "sim-default",
            Name: "Default Router",
            DriverType: "SimulatedRouter",
            Host: "simulated",
            Port: 0,
            Enabled: true));

        await driver.StartAsync();

        var capabilities = InMemoryDeviceRegistry.ResolveCapabilities(driver);
        Assert.Equal(["RouterControl", "RouterLockControl"], capabilities);

        var ports = await ((IRouterControl)driver).GetPortsAsync();
        Assert.Equal(8, ports.Count(p => p.Direction == RouterPortDirection.Input));
        Assert.Equal(8, ports.Count(p => p.Direction == RouterPortDirection.Output));
        Assert.True(ports.Single(p => p.Direction == RouterPortDirection.Output && p.Index == 7).IsLocked);
    }
}
