using System.Collections.Concurrent;
using System.Net;
using Broadcast.Contracts.Events;
using Broadcast.Core;
using Broadcast.Drivers.Swp08;
using Broadcast.Drivers.TslUmd;
using Broadcast.Infrastructure.Messaging;
using Broadcast.Protocols.TslUmd;
using Broadcast.Simulators;
using Broadcast.Transports;

namespace Broadcast.Tests;

public sealed class SimulatorsIntegrationTests
{
    [Fact]
    public async Task Swp08TcpSimulator_WithSwp08Driver_RoutesCrosspointsAndHandlesReconnect()
    {
        await using var simulator = new Swp08TcpSimulator(port: 0, inputCount: 24, outputCount: 24);
        await simulator.StartListeningAsync();

        using var eventBus = new InMemoryEventBus();
        var transportOptions = new TcpTransportOptions("127.0.0.1", simulator.Port)
        {
            ReadTimeout = TimeSpan.FromMilliseconds(150),
            WriteTimeout = TimeSpan.FromSeconds(2),
            ReconnectPolicy = new ExponentialBackoffOptions(
                TimeSpan.FromMilliseconds(40),
                TimeSpan.FromMilliseconds(150),
                MaxAttempts: 2)
        };

        await using var transport = new TcpTransport(transportOptions);
        var device = new Device("swp-sim-1", "Sim SW-P-08", "VideoRouter", "Swp08", $"127.0.0.1:{simulator.Port}");
        await using var driver = new Swp08Driver(
            device,
            transport,
            eventBus,
            inputCount: 24,
            outputCount: 24,
            ackTimeout: TimeSpan.FromSeconds(2),
            reconnectDelay: TimeSpan.FromMilliseconds(60));

        var crosspointEvents = new ConcurrentQueue<CrosspointChangedEvent>();
        var raisedAlarms = new ConcurrentQueue<AlarmRaisedEvent>();
        var clearedAlarms = new ConcurrentQueue<AlarmClearedEvent>();

        using var subCts = new CancellationTokenSource();
        var subReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var eventStream = eventBus.SubscribeAllAsync(subCts.Token);
        var pumpTask = Task.Run(async () =>
        {
            subReady.SetResult();
            await foreach (var evt in eventStream.ConfigureAwait(false))
            {
                switch (evt)
                {
                    case CrosspointChangedEvent xpt:
                        crosspointEvents.Enqueue(xpt);
                        break;
                    case AlarmRaisedEvent raised:
                        raisedAlarms.Enqueue(raised);
                        break;
                    case AlarmClearedEvent cleared:
                        clearedAlarms.Enqueue(cleared);
                        break;
                }
            }
        });
        await subReady.Task;

        await driver.StartAsync();
        await WaitForConditionAsync(() => simulator.ConnectedClientCount == 1);

        // Destination 16 exercises DLE (0x10) byte stuffing end-to-end.
        var routed = await ((Contracts.IRouterControl)driver).TakeAsync(destinationIndex: 16, sourceIndex: 5);
        Assert.Equal(16, routed.DestinationIndex);
        Assert.Equal(5, routed.SourceIndex);

        await WaitForConditionAsync(() =>
            crosspointEvents.Any(e => e.Crosspoint.DestinationIndex == 16 && e.Crosspoint.SourceIndex == 5));
        Assert.Equal(5, simulator.GetRoutingSnapshot()[(0, 0, 16)]);

        // Drop TCP listener -> AlarmRaisedEvent(CONNECTION_LOST)
        await simulator.StopListeningAndDropClientsAsync();
        await WaitForConditionAsync(() =>
            raisedAlarms.Any(a => a.Alarm.Code == Swp08Driver.ConnectionLostAlarmCode));

        // Restore TCP listener -> reconnect + AlarmClearedEvent(CONNECTION_LOST)
        await simulator.StartListeningAsync();
        await WaitForConditionAsync(() =>
            clearedAlarms.Any(a => a.Alarm.Code == Swp08Driver.ConnectionLostAlarmCode));
        Assert.Equal(ConnectionState.Connected, driver.ConnectionState);

        await subCts.CancelAsync();
        await driver.StopAsync();
        try { await pumpTask; } catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task TslUmdSimulator_UdpV31_And_TcpV50_WorkEndToEndWithTslUmdDriver()
    {
        // 1. UDP v3.1 bidirectional test
        await using var udpSim = new TslUmdSimulator(
            port: 0,
            useTcp: false,
            version: TslUmdVersion.V31,
            useDleStx: false);
        await udpSim.StartListeningAsync();

        using var udpBus = new InMemoryEventBus();
        await using var udpTransport = new UdpTransport(new UdpTransportOptions("127.0.0.1", udpSim.Port, LocalPort: 0)
        {
            ReadTimeout = TimeSpan.FromMilliseconds(150),
            WriteTimeout = TimeSpan.FromSeconds(2)
        });
        var udpDevice = new Device("tsl-sim-udp", "TSL UDP Sim", "TallyDisplay", "TslUmd", $"127.0.0.1:{udpSim.Port}");
        await using var udpDriver = new TslUmdDriver(udpDevice, udpTransport, udpBus, version: TslUmdVersion.V31, useDleStx: false);

        var udpEvents = new ConcurrentQueue<TallyChangedEvent>();
        using var udpSubCts = new CancellationTokenSource();
        var udpReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var udpStream = udpBus.SubscribeAsync<TallyChangedEvent>(udpSubCts.Token);
        var udpPump = Task.Run(async () =>
        {
            udpReady.SetResult();
            await foreach (var evt in udpStream.ConfigureAwait(false))
            {
                udpEvents.Enqueue(evt);
            }
        });
        await udpReady.Task;

        await udpDriver.StartAsync();
        await udpDriver.SendUmdAsync(new UmdUpdate(Index: 4, Text: "CAM 5", LeftTally: TallyState.Off, RightTally: TallyState.Red, TextTally: TallyState.Off));

        await WaitForConditionAsync(() => udpSim.GetDisplaysSnapshot().Any(d => d.Index == 4 && d.Text == "CAM 5"));

        // Send UMD back from simulator to driver's bound UDP port
        await udpSim.SendUpdateAsync(
            new UmdUpdate(Index: 9, Text: "MON 9", LeftTally: TallyState.Green, RightTally: TallyState.Off, TextTally: TallyState.Off),
            targetEndPoint: new IPEndPoint(IPAddress.Loopback, udpTransport.BoundLocalPort!.Value));

        await WaitForConditionAsync(() => udpEvents.Any(e => e.Update.Index == 9 && e.Update.Text == "MON 9"));

        await udpSubCts.CancelAsync();
        await udpDriver.StopAsync();
        try { await udpPump; } catch (OperationCanceledException) { }

        // 2. TCP v5.0 (DLE/STX) bidirectional test
        await using var tcpSim = new TslUmdSimulator(
            port: 0,
            useTcp: true,
            version: TslUmdVersion.V50,
            useDleStx: true);
        await tcpSim.StartListeningAsync();

        using var tcpBus = new InMemoryEventBus();
        await using var tcpTransport = new TcpTransport(new TcpTransportOptions("127.0.0.1", tcpSim.Port)
        {
            ReadTimeout = TimeSpan.FromMilliseconds(150),
            WriteTimeout = TimeSpan.FromSeconds(2)
        });
        var tcpDevice = new Device("tsl-sim-tcp", "TSL TCP Sim", "TallyDisplay", "TslUmd", $"127.0.0.1:{tcpSim.Port}");
        await using var tcpDriver = new TslUmdDriver(tcpDevice, tcpTransport, tcpBus, version: TslUmdVersion.V50, useDleStx: true);

        var tcpEvents = new ConcurrentQueue<TallyChangedEvent>();
        using var tcpSubCts = new CancellationTokenSource();
        var tcpReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tcpStream = tcpBus.SubscribeAsync<TallyChangedEvent>(tcpSubCts.Token);
        var tcpPump = Task.Run(async () =>
        {
            tcpReady.SetResult();
            await foreach (var evt in tcpStream.ConfigureAwait(false))
            {
                tcpEvents.Enqueue(evt);
            }
        });
        await tcpReady.Task;

        await tcpDriver.StartAsync();
        await WaitForConditionAsync(() => tcpSim.ConnectedClientCount == 1);

        await tcpDriver.SendUmdAsync(new UmdUpdate(Index: 12, Text: "STUDIO 1", LeftTally: TallyState.Amber, RightTally: TallyState.Green, TextTally: TallyState.Red, Screen: 2));
        await WaitForConditionAsync(() => tcpSim.GetDisplaysSnapshot().Any(d => d.Screen == 2 && d.Index == 12 && d.Text == "STUDIO 1"));

        await tcpSim.SendUpdateAsync(new UmdUpdate(Index: 0xFE, Text: "TX MAIN", LeftTally: TallyState.Red, RightTally: TallyState.Off, TextTally: TallyState.Amber, Screen: 0xFE));
        await WaitForConditionAsync(() => tcpEvents.Any(e => e.Update.Screen == 0xFE && e.Update.Index == 0xFE && e.Update.Text == "TX MAIN"));

        await tcpSubCts.CancelAsync();
        await tcpDriver.StopAsync();
        try { await tcpPump; } catch (OperationCanceledException) { }
    }

    private static async Task WaitForConditionAsync(Func<bool> predicate, int timeoutSeconds = 5)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(timeoutSeconds);
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (predicate())
            {
                return;
            }

            await Task.Delay(20);
        }

        throw new TimeoutException("Timed out waiting for simulator integration condition.");
    }
}
