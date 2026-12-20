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
        Assert.False(driver is ITelemetryProvider);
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
                transport.EnqueueIncoming(Encoding.UTF8.GetBytes("ACK\n\nVIDEO OUTPUT ROUTING:\n0 1\n\n"));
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
}
