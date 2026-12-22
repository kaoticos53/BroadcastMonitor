using System.Text;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Core;
using Broadcast.Drivers.Videohub;
using Broadcast.Infrastructure.Messaging;
using Broadcast.Tests.Fakes;

namespace Broadcast.Tests;

public sealed class VideohubDriverTests
{
    private static Device CreateDevice() =>
        new("vh-1", "Main Videohub", "VideoRouter", "Videohub", "127.0.0.1:9990");

    [Fact]
    public void Driver_ExposesOnlyExpectedCapabilities()
    {
        using var bus = new InMemoryEventBus();
        var transport = new FakeTransport();
        IDeviceDriver driver = new VideohubDriver(CreateDevice(), transport, bus);

        Assert.IsAssignableFrom<IDeviceDriver>(driver);
        Assert.IsAssignableFrom<IRouterControl>(driver);
        Assert.IsAssignableFrom<IRouterLockControl>(driver);
        Assert.IsAssignableFrom<IRouterConfigurationControl>(driver);
        Assert.IsAssignableFrom<ITelemetryProvider>(driver);
        Assert.False(driver is IAlarmSource);
    }

    [Fact]
    public async Task Driver_ParsesInitialDump_PublishesEvents_AndRoutesWithAck()
    {
        using var bus = new InMemoryEventBus();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        var crosspointStream = bus.SubscribeAsync<CrosspointChangedEvent>(cts.Token);
        var stateStream = bus.SubscribeAsync<ConnectionStateChangedEvent>(cts.Token);

        var receivedCrosspoints = new List<CrosspointChangedEvent>();
        var receivedStates = new List<ConnectionStateChangedEvent>();

        var xptReader = Task.Run(async () =>
        {
            await foreach (var evt in crosspointStream)
            {
                receivedCrosspoints.Add(evt);
                if (receivedCrosspoints.Count >= 3)
                {
                    break;
                }
            }
        }, cts.Token);

        var stateReader = Task.Run(async () =>
        {
            await foreach (var evt in stateStream)
            {
                receivedStates.Add(evt);
                if (receivedStates.Count >= 2)
                {
                    break;
                }
            }
        }, cts.Token);

        await using var transport = new FakeTransport();
        transport.OnSendAsync = (bytes, _) =>
        {
            var text = Encoding.UTF8.GetString(bytes);
            if (text.StartsWith("VIDEO OUTPUT ROUTING:\n0 1\n\n", StringComparison.Ordinal))
            {
                transport.EnqueueIncoming(Encoding.UTF8.GetBytes("VIDEO OUTPUT ROUTING:\n0 1\n\nACK\n\n"));
            }
            return Task.CompletedTask;
        };

        await using var driver = new VideohubDriver(CreateDevice(), transport, bus);
        await driver.StartAsync(cts.Token);

        const string initialDump =
            "VIDEOHUB DEVICE:\n" +
            "Model name: Smart Videohub 12x12\n" +
            "Video inputs: 2\n" +
            "Video outputs: 2\n\n" +
            "INPUT LABELS:\n" +
            "0 Cam 1\n" +
            "1 Cam 2\n\n" +
            "OUTPUT LABELS:\n" +
            "0 PGM\n" +
            "1 PVW\n\n" +
            "VIDEO OUTPUT ROUTING:\n" +
            "0 0\n" +
            "1 1\n\n" +
            "VIDEO OUTPUT LOCKS:\n" +
            "0 U\n" +
            "1 O\n\n";

        transport.EnqueueIncoming(Encoding.UTF8.GetBytes(initialDump));

        // Wait until initial routing events are received.
        var deadline = DateTimeOffset.UtcNow.AddSeconds(3);
        while (DateTimeOffset.UtcNow < deadline)
        {
            var xpts = await driver.GetCrosspointsAsync(cts.Token);
            if (xpts.Count == 2 && xpts.Any(c => c.DestinationIndex == 1 && c.IsLocked))
            {
                break;
            }
            await Task.Delay(15, cts.Token);
        }

        var ports = await driver.GetPortsAsync(cts.Token);
        Assert.Equal(4, ports.Count);
        Assert.Contains(ports, p => p.Direction == RouterPortDirection.Input && p.Index == 0 && p.Label == "Cam 1");
        Assert.Contains(ports, p => p.Direction == RouterPortDirection.Output && p.Index == 1 && p.Label == "PVW" && p.IsLocked);

        // Route locked destination -> rejected.
        await Assert.ThrowsAsync<InvalidOperationException>(() => driver.RouteAsync(1, 0, "Video", cts.Token));

        // Route unlocked destination -> ACK + updated crosspoint.
        var routed = await driver.RouteAsync(0, 1, "Video", cts.Token);
        Assert.Equal(0, routed.DestinationIndex);
        Assert.Equal(1, routed.SourceIndex);

        await Task.WhenAll(xptReader, stateReader);

        Assert.Contains(receivedStates, s => s.CurrentState == ConnectionState.Connected);
        Assert.Equal(3, receivedCrosspoints.Count);
        Assert.Equal(1, receivedCrosspoints[^1].Crosspoint.SourceIndex);
    }

    [Fact]
    public async Task Driver_HandlesNakAndExecuteCommand()
    {
        using var bus = new InMemoryEventBus();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        await using var transport = new FakeTransport();
        transport.OnSendAsync = (bytes, _) =>
        {
            var text = Encoding.UTF8.GetString(bytes);
            if (text.StartsWith("PING:", StringComparison.Ordinal))
            {
                transport.EnqueueIncoming(Encoding.UTF8.GetBytes("ACK\n\n"));
            }
            else if (text.StartsWith("VIDEO OUTPUT ROUTING:", StringComparison.Ordinal))
            {
                transport.EnqueueIncoming(Encoding.UTF8.GetBytes("NAK\n\n"));
            }
            return Task.CompletedTask;
        };

        await using var driver = new VideohubDriver(CreateDevice(), transport, bus);
        await driver.StartAsync(cts.Token);

        var pingResult = await driver.ExecuteCommandAsync(new Command("cmd-1", "vh-1", "ping"), cts.Token);
        Assert.True(pingResult.Succeeded);

        var nakEx = await Assert.ThrowsAsync<InvalidOperationException>(() => driver.RouteAsync(0, 2, "Video", cts.Token));
        Assert.Contains("NAK", nakEx.Message, StringComparison.OrdinalIgnoreCase);

        var unsupported = await driver.ExecuteCommandAsync(new Command("cmd-2", "vh-1", "unknown_op"), cts.Token);
        Assert.False(unsupported.Succeeded);
    }

    [Fact]
    public async Task Driver_EmitsParameterEventsForDeviceAndStatus_AndCrosspointEventForLockChange()
    {
        using var bus = new InMemoryEventBus();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        var paramEvents = new List<ParameterChangedEvent>();
        var xptEvents = new List<CrosspointChangedEvent>();

        var allStream = bus.SubscribeAllAsync(cts.Token);
        var reader = Task.Run(async () =>
        {
            await foreach (var evt in allStream)
            {
                if (evt is ParameterChangedEvent p) paramEvents.Add(p);
                if (evt is CrosspointChangedEvent x) xptEvents.Add(x);
            }
        }, cts.Token);

        await using var transport = new FakeTransport();
        await using var driver = new VideohubDriver(CreateDevice(), transport, bus);
        await driver.StartAsync(cts.Token);

        const string dump =
            "VIDEOHUB DEVICE:\n" +
            "Model name: Smart Videohub 20x20\n" +
            "Video inputs: 2\n" +
            "Video outputs: 2\n" +
            "Serial ports: 1\n\n" +
            "VIDEO INPUT STATUS:\n" +
            "0 BNC\n\n" +
            "VIDEO OUTPUT STATUS:\n" +
            "0 Optical\n\n" +
            "SERIAL PORT STATUS:\n" +
            "0 RS422\n\n" +
            "VIDEO OUTPUT ROUTING:\n" +
            "0 1\n\n" +
            "VIDEO OUTPUT LOCKS:\n" +
            "0 O\n\n";

        transport.EnqueueIncoming(Encoding.UTF8.GetBytes(dump));

        var deadline = DateTimeOffset.UtcNow.AddSeconds(3);
        while (DateTimeOffset.UtcNow < deadline && (paramEvents.Count < 7 || xptEvents.Count < 2))
        {
            await Task.Delay(15, cts.Token);
        }

        await cts.CancelAsync();
        try { await reader; } catch (OperationCanceledException) { }

        Assert.Contains(paramEvents, e => e.Parameter.Id == "model_name" && Equals(e.Parameter.Value, "Smart Videohub 20x20"));
        Assert.Contains(paramEvents, e => e.Parameter.Id == "input_0_status" && Equals(e.Parameter.Value, "BNC"));
        Assert.Contains(paramEvents, e => e.Parameter.Id == "output_0_status" && Equals(e.Parameter.Value, "Optical"));
        Assert.Contains(paramEvents, e => e.Parameter.Id == "serial_0_status" && Equals(e.Parameter.Value, "RS422"));

        Assert.Equal(2, xptEvents.Count);
        Assert.False(xptEvents[0].Crosspoint.IsLocked);
        Assert.True(xptEvents[1].Crosspoint.IsLocked);
    }

    [Fact]
    public async Task Driver_EnforcesMaxInFlightWindowOfFour_Fifo()
    {
        using var bus = new InMemoryEventBus();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        await using var transport = new FakeTransport();
        await using var driver = new VideohubDriver(
            CreateDevice(),
            transport,
            bus,
            ackTimeout: TimeSpan.FromSeconds(3),
            maxInFlightCommands: VideohubDriver.DefaultMaxInFlightCommands);

        await driver.StartAsync(cts.Token);

        var tasks = Enumerable.Range(1, 5)
            .Select(i => driver.ExecuteCommandAsync(new Command($"p-{i}", "vh-1", "ping"), cts.Token))
            .ToArray();

        // Wait for the first 4 commands to hit the wire.
        var deadline = DateTimeOffset.UtcNow.AddSeconds(2);
        while (DateTimeOffset.UtcNow < deadline && transport.SentPayloads.Count < 4)
        {
            await Task.Delay(10, cts.Token);
        }

        await Task.Delay(50, cts.Token);
        Assert.Equal(4, transport.SentPayloads.Count);

        // First ACK releases one slot so command 5 can be sent.
        transport.EnqueueIncoming(Encoding.UTF8.GetBytes("ACK\n\n"));

        deadline = DateTimeOffset.UtcNow.AddSeconds(2);
        while (DateTimeOffset.UtcNow < deadline && transport.SentPayloads.Count < 5)
        {
            await Task.Delay(10, cts.Token);
        }

        Assert.Equal(5, transport.SentPayloads.Count);

        for (var i = 0; i < 4; i++)
        {
            transport.EnqueueIncoming(Encoding.UTF8.GetBytes("ACK\n\n"));
        }

        var results = await Task.WhenAll(tasks);
        Assert.All(results, r => Assert.True(r.Succeeded));
    }

    [Fact]
    public async Task Driver_TimeoutFlushesAllInFlightCommands()
    {
        using var bus = new InMemoryEventBus();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        await using var transport = new FakeTransport();
        await using var driver = new VideohubDriver(
            CreateDevice(),
            transport,
            bus,
            ackTimeout: TimeSpan.FromMilliseconds(120));

        await driver.StartAsync(cts.Token);

        var first = driver.RouteAsync(0, 1, "Video", cts.Token);
        var second = driver.RouteAsync(1, 2, "Video", cts.Token);

        await Assert.ThrowsAsync<TimeoutException>(() => first);
        await Assert.ThrowsAsync<TimeoutException>(() => second);
    }

    [Fact]
    public async Task Driver_SupportsRouteMultipleAndSerialLabelAndForceUnlock()
    {
        using var bus = new InMemoryEventBus();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        var sentBlocks = new List<string>();
        await using var transport = new FakeTransport();
        transport.OnSendAsync = (bytes, _) =>
        {
            var text = Encoding.UTF8.GetString(bytes);
            sentBlocks.Add(text);
            transport.EnqueueIncoming(Encoding.UTF8.GetBytes("ACK\n\n"));
            return Task.CompletedTask;
        };

        await using var driver = new VideohubDriver(CreateDevice(), transport, bus);
        await driver.StartAsync(cts.Token);

        var routes = await driver.RouteMultipleAsync(
            new Dictionary<int, int> { [0] = 3, [2] = 1 },
            level: "Video",
            ignoreLock: true,
            cancellationToken: cts.Token);

        Assert.Equal(2, routes.Count);
        Assert.Equal("VIDEO OUTPUT ROUTING:\n0 3\n2 1\n\n", sentBlocks[0]);

        var serialLabelRes = await driver.ExecuteCommandAsync(
            new Command("cmd-s", "vh-1", "set_serial_label", new Dictionary<string, object?>
            {
                ["index"] = 0,
                ["label"] = "Deck 1"
            }),
            cts.Token);
        Assert.True(serialLabelRes.Succeeded);
        Assert.Equal("SERIAL PORT LABELS:\n0 Deck 1\n\n", sentBlocks[1]);

        var forceUnlockRes = await driver.ExecuteCommandAsync(
            new Command("cmd-u", "vh-1", "force_unlock", new Dictionary<string, object?>
            {
                ["destination"] = 1,
                ["level"] = "Monitoring"
            }),
            cts.Token);
        Assert.True(forceUnlockRes.Succeeded);
        Assert.Equal("MONITORING OUTPUT LOCKS:\n1 F\n\n", sentBlocks[2]);
    }
}
