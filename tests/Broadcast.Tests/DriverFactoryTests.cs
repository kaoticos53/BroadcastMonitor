using Broadcast.Contracts;
using Broadcast.Core;
using Broadcast.Drivers.Nmos;
using Broadcast.Drivers.Snmp;
using Broadcast.Drivers.Swp08;
using Broadcast.Drivers.TslUmd;
using Broadcast.Drivers.Videohub;
using Broadcast.Infrastructure.Messaging;
using Broadcast.Infrastructure.Profiles;
using Broadcast.Infrastructure.Runtime;
using Broadcast.Infrastructure.Scheduling;

namespace Broadcast.Tests;

public sealed class DriverFactoryTests
{
    private static string ProfilesDirectory =>
        Path.Combine(AppContext.BaseDirectory, "profiles");

    private static DriverFactory CreateFactory(
        InMemoryEventBus bus,
        PollingScheduler scheduler,
        IEnumerable<DriverRegistration>? extras = null) =>
        new(
            eventBus: bus,
            pollingScheduler: scheduler,
            profileLoader: new SnmpProfileLoader(),
            options: new DriverFactoryOptions(ProfilesDirectory),
            additionalRegistrations: extras);

    [Fact]
    public void Create_Videohub_ReturnsRouterDriverOnly()
    {
        using var bus = new InMemoryEventBus();
        using var schedulerCts = new CancellationTokenSource();
        var scheduler = new PollingScheduler();
        var factory = CreateFactory(bus, scheduler);

        var config = new DeviceConfiguration(
            Id: "vh-1",
            Name: "Main Videohub",
            DriverType: "Videohub",
            Host: "127.0.0.1",
            Port: 9990,
            Enabled: true);

        IDeviceDriver driver = factory.Create(config);

        Assert.IsType<VideohubDriver>(driver);
        Assert.IsAssignableFrom<IRouterControl>(driver);
        Assert.IsAssignableFrom<IRouterLockControl>(driver);
        Assert.IsAssignableFrom<IRouterConfigurationControl>(driver);
        Assert.IsAssignableFrom<ITelemetryProvider>(driver);
        Assert.False(driver is IAlarmSource);
    }

    [Fact]
    public void Create_Swp08_ReturnsRouterDriverOnly()
    {
        using var bus = new InMemoryEventBus();
        var scheduler = new PollingScheduler();
        var factory = CreateFactory(bus, scheduler);

        Assert.Contains("Swp08", factory.SupportedDriverTypes);

        var config = new DeviceConfiguration(
            Id: "swp-1",
            Name: "Pro-Bel SW-P-08",
            DriverType: "Swp08",
            Host: "127.0.0.1",
            Port: 8910,
            Enabled: true,
            SettingsJson: "{\"matrix\":0,\"level\":0,\"inputCount\":16,\"outputCount\":16}");

        IDeviceDriver driver = factory.Create(config);

        Assert.IsType<Swp08Driver>(driver);
        Assert.IsAssignableFrom<IRouterControl>(driver);
        Assert.False(driver is ITelemetryProvider);
        Assert.False(driver is IAlarmSource);
    }

    [Fact]
    public void Create_TslUmd_ReturnsTallyDisplayDriverOnly()
    {
        using var bus = new InMemoryEventBus();
        var scheduler = new PollingScheduler();
        var factory = CreateFactory(bus, scheduler);

        Assert.Contains("TslUmd", factory.SupportedDriverTypes);

        var udpV31Config = new DeviceConfiguration(
            Id: "tsl-udp-1",
            Name: "TSL UMD 3.1 UDP",
            DriverType: "TslUmd",
            Host: "127.0.0.1",
            Port: 40001,
            Enabled: true,
            SettingsJson: "{\"version\":\"3.1\",\"transport\":\"udp\",\"localPort\":0}");

        IDeviceDriver udpDriver = factory.Create(udpV31Config);
        Assert.IsType<TslUmdDriver>(udpDriver);
        Assert.IsAssignableFrom<ITallyDisplay>(udpDriver);
        Assert.False(udpDriver is IRouterControl);
        Assert.False(udpDriver is ITelemetryProvider);
        Assert.False(udpDriver is IAlarmSource);

        var tcpV50Config = new DeviceConfiguration(
            Id: "tsl-tcp-1",
            Name: "TSL UMD 5.0 TCP",
            DriverType: "TslUmd",
            Host: "127.0.0.1",
            Port: 40001,
            Enabled: true,
            SettingsJson: "{\"version\":\"5.0\",\"transport\":\"tcp\",\"dleStx\":\"true\",\"brightness\":2}");

        IDeviceDriver tcpDriver = factory.Create(tcpV50Config);
        Assert.IsType<TslUmdDriver>(tcpDriver);
        Assert.IsAssignableFrom<ITallyDisplay>(tcpDriver);
        Assert.False(tcpDriver is IRouterControl);
        Assert.False(tcpDriver is ITelemetryProvider);
        Assert.False(tcpDriver is IAlarmSource);
    }

    [Fact]
    public void Create_Nmos_ReturnsRouterDriverOnly()
    {
        using var bus = new InMemoryEventBus();
        var scheduler = new PollingScheduler();
        var factory = CreateFactory(bus, scheduler);

        Assert.Contains("Nmos", factory.SupportedDriverTypes);

        var config = new DeviceConfiguration(
            Id: "nmos-1",
            Name: "NMOS Registry",
            DriverType: "Nmos",
            Host: "127.0.0.1",
            Port: 8080,
            Enabled: true,
            SettingsJson: "{\"scheme\":\"http\",\"apiVersion\":\"v1.3\",\"connectionApiVersion\":\"v1.1\",\"pollIntervalSeconds\":10}");

        IDeviceDriver driver = factory.Create(config);

        Assert.IsType<NmosRouterDriver>(driver);
        Assert.IsAssignableFrom<IRouterControl>(driver);
        Assert.False(driver is ITelemetryProvider);
        Assert.False(driver is IAlarmSource);
        Assert.False(driver is ITallyDisplay);
    }

    [Fact]
    public void Create_SnmpGeneric_LoadsProfileFromProfilesDirectory()
    {
        using var bus = new InMemoryEventBus();
        var scheduler = new PollingScheduler();
        var factory = CreateFactory(bus, scheduler);

        var config = new DeviceConfiguration(
            Id: "snmp-1",
            Name: "Windows Server",
            DriverType: "SnmpGeneric",
            Host: "127.0.0.1",
            Port: 161,
            Enabled: true,
            ProfilePath: "windows-lhm.json",
            SettingsJson: "{\"community\":\"monitor\"}");

        IDeviceDriver driver = factory.Create(config);

        var snmpDriver = Assert.IsType<SnmpGenericDriver>(driver);
        Assert.Equal("windows-lhm", snmpDriver.Profile.ProfileId);
        Assert.IsAssignableFrom<ITelemetryProvider>(driver);
        Assert.IsAssignableFrom<IAlarmSource>(driver);
        Assert.False(driver is IRouterControl);
    }

    [Fact]
    public void Create_SupportsDynamicallyRegisteredFutureDriver()
    {
        using var bus = new InMemoryEventBus();
        var scheduler = new PollingScheduler();

        var customRegistration = new DriverRegistration(
            "CustomFutureDriver",
            cfg => new StubDeviceDriver(new Device(cfg.Id, cfg.Name, "Custom", cfg.DriverType, $"{cfg.Host}:{cfg.Port}")));

        var factory = CreateFactory(bus, scheduler, [customRegistration]);

        Assert.Contains("CustomFutureDriver", factory.SupportedDriverTypes);

        var config = new DeviceConfiguration("custom-1", "Future Box", "CustomFutureDriver", "10.0.0.99", 5000);
        var driver = factory.Create(config);

        Assert.IsType<StubDeviceDriver>(driver);
        Assert.Equal("custom-1", driver.Device.Id);
    }

    [Fact]
    public void Create_RejectsUnknownDriverType_AndPathTraversalProfile()
    {
        using var bus = new InMemoryEventBus();
        var scheduler = new PollingScheduler();
        var factory = CreateFactory(bus, scheduler);

        Assert.Throws<NotSupportedException>(() =>
            factory.Create(new DeviceConfiguration("x-1", "Unknown", "NoSuchDriver", "127.0.0.1", 1234)));

        Assert.Throws<ArgumentException>(() =>
            factory.Create(new DeviceConfiguration("s-1", "Traversal", "SnmpGeneric", "127.0.0.1", 161, ProfilePath: "../secret.json")));

        Assert.Throws<ArgumentException>(() =>
            factory.Create(new DeviceConfiguration("s-2", "MissingProfile", "SnmpGeneric", "127.0.0.1", 161, ProfilePath: null)));
    }

    private sealed class StubDeviceDriver(Device device) : IDeviceDriver
    {
        public Device Device { get; } = device;
        public ConnectionState ConnectionState => ConnectionState.Disconnected;
        public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<CommandResult> ExecuteCommandAsync(Command command, CancellationToken cancellationToken = default) =>
            Task.FromResult(new CommandResult(command.Id, true));
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
