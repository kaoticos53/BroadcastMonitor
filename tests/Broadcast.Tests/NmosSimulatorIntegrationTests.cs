using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Core;
using Broadcast.Drivers.Nmos;
using Broadcast.Infrastructure.Messaging;
using Broadcast.Simulators;
using Broadcast.Simulators.Profiles;
using Broadcast.Transports;

namespace Broadcast.Tests;

public sealed class NmosSimulatorIntegrationTests
{
    private static string SimulatorsDir => Path.Combine(AppContext.BaseDirectory, "simulators");

    [Fact]
    public async Task NmosHttpSimulator_WithNmosRouterDriver_DiscoversRoutesAndHandlesOutageAndRecovery()
    {
        await using var simulator = new NmosHttpSimulator(port: 0, senderCount: 4, receiverCount: 2);
        await simulator.StartListeningAsync();

        Assert.True(simulator.IsListening);
        Assert.True(simulator.Port > 0);

        using var bus = new InMemoryEventBus();
        var events = new List<IDomainEvent>();
        using var cts = new CancellationTokenSource();
        var collectTask = CollectEventsAsync(bus, events, cts.Token);

        var options = HttpRestTransportOptions.FromHostPort("127.0.0.1", simulator.Port) with
        {
            ConnectTimeout = TimeSpan.FromSeconds(2),
            ReadTimeout = TimeSpan.FromSeconds(2),
            WriteTimeout = TimeSpan.FromSeconds(2)
        };
        await using var transport = new HttpRestTransport(options);
        var device = new Device("nmos-sim-1", "NMOS Lab", "VideoRouter", "Nmos", $"127.0.0.1:{simulator.Port}");
        await using var driver = new NmosRouterDriver(device, transport, bus);

        await driver.StartAsync();

        Assert.Equal(ConnectionState.Connected, driver.ConnectionState);
        var ports = await driver.GetPortsAsync();
        Assert.Equal(4, ports.Count(p => p.Direction == RouterPortDirection.Input));
        Assert.Equal(2, ports.Count(p => p.Direction == RouterPortDirection.Output));

        // Execute full TakeAsync: GET SDP /transportfile + PATCH /staged.
        var routed = await driver.TakeAsync(destinationIndex: 0, sourceIndex: 2, level: "Video");
        Assert.Equal(2, routed.SourceIndex);
        Assert.Equal(0, routed.DestinationIndex);

        var simSnapshot = simulator.GetRoutingSnapshot();
        Assert.Equal(2, simSnapshot[0]);

        await WaitUntilAsync(() => events.OfType<CrosspointChangedEvent>().Any(e => e.Crosspoint.SourceIndex == 2));

        // Add dynamic sender -> RefreshInventoryAsync emits RouterInventoryChangedEvent preserving indices.
        simulator.AddDynamicSender("LIVE CAM 9", "urn:x-nmos:format:video");
        Assert.True(await driver.RefreshInventoryAsync());

        var updatedPorts = await driver.GetPortsAsync();
        Assert.Equal(5, updatedPorts.Count(p => p.Direction == RouterPortDirection.Input));
        Assert.Equal(4, updatedPorts.Single(p => p.Label == "LIVE CAM 9").Index);
        await WaitUntilAsync(() => events.OfType<RouterInventoryChangedEvent>().Count() >= 2);

        // Outage -> Faulted + Critical CONNECTION_LOST alarm.
        await simulator.StopListeningAndDropClientsAsync();
        Assert.False(simulator.IsListening);
        Assert.False(await driver.RefreshInventoryAsync());
        Assert.Equal(ConnectionState.Faulted, driver.ConnectionState);
        await WaitUntilAsync(() => events.OfType<AlarmRaisedEvent>().Any(e =>
            e.Alarm.Code == NmosRouterDriver.ConnectionLostAlarmCode && e.Alarm.Severity == AlarmSeverity.Critical));

        // Recovery -> Connected + AlarmClearedEvent.
        await simulator.StartListeningAsync();
        Assert.True(simulator.IsListening);
        Assert.True(await driver.RefreshInventoryAsync());
        Assert.Equal(ConnectionState.Connected, driver.ConnectionState);
        await WaitUntilAsync(() => events.OfType<AlarmClearedEvent>().Any(e =>
            e.Alarm.Code == NmosRouterDriver.ConnectionLostAlarmCode));

        await cts.CancelAsync();
        await IgnoreCancellationAsync(collectTask);
    }

    [Fact]
    public async Task NmosHttpSimulator_LoadsDeclarativeProfile_AndSupportsFaultInjection()
    {
        var profile = SimulatorProfileLoader.LoadFromFile(Path.Combine(SimulatorsDir, "nmos-studio-ip.json"));
        Assert.Equal(SimulatorProtocol.Nmos, profile.Protocol);
        Assert.NotNull(profile.Nmos);

        var faults = new FaultInjectionOptions { NakEveryNCommands = 1 };
        await using var simulator = new NmosHttpSimulator(profile.Nmos!, port: 0, faultOptions: faults);
        await simulator.StartListeningAsync();

        using var bus = new InMemoryEventBus();
        var events = new List<IDomainEvent>();
        using var cts = new CancellationTokenSource();
        var collectTask = CollectEventsAsync(bus, events, cts.Token);

        var options = HttpRestTransportOptions.FromHostPort("127.0.0.1", simulator.Port);
        await using var transport = new HttpRestTransport(options);
        var device = new Device("nmos-profile-1", profile.Name, "VideoRouter", "Nmos", $"127.0.0.1:{simulator.Port}");
        await using var driver = new NmosRouterDriver(device, transport, bus);

        await driver.StartAsync();

        var ports = await driver.GetPortsAsync();
        Assert.Equal(8, ports.Count(p => p.Direction == RouterPortDirection.Input));
        Assert.Equal(8, ports.Count(p => p.Direction == RouterPortDirection.Output));
        Assert.Contains(ports, p => p.Label == "CAM 1 UHD");
        Assert.Contains(ports, p => p.Label == "MIXER IN 1" && p.Level == "Audio");

        await Assert.ThrowsAsync<InvalidOperationException>(() => driver.TakeAsync(0, 3));
        await WaitUntilAsync(() => events.OfType<AlarmRaisedEvent>().Any(e =>
            e.Alarm.Code == NmosRouterDriver.RouteFailedAlarmCode));

        await cts.CancelAsync();
        await IgnoreCancellationAsync(collectTask);
    }

    private static async Task CollectEventsAsync(InMemoryEventBus bus, List<IDomainEvent> events, CancellationToken ct)
    {
        await foreach (var evt in bus.SubscribeAllAsync(ct))
        {
            lock (events)
            {
                events.Add(evt);
            }
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 3000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            lock (condition)
            {
                if (condition())
                {
                    return;
                }
            }

            await Task.Delay(15);
        }

        Assert.True(condition(), "Timed out waiting for expected condition.");
    }

    private static async Task IgnoreCancellationAsync(Task task)
    {
        try
        {
            await task;
        }
        catch (OperationCanceledException)
        {
        }
    }
}
