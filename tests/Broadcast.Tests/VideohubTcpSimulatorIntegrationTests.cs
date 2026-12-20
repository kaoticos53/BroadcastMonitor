using System.Net;
using System.Net.Sockets;
using System.Text;
using Broadcast.Contracts.Events;
using Broadcast.Core;
using Broadcast.Drivers.Videohub;
using Broadcast.Infrastructure.Messaging;
using Broadcast.Simulators;
using Broadcast.Transports;

namespace Broadcast.Tests;

public sealed class VideohubTcpSimulatorIntegrationTests
{
    [Fact]
    public async Task VideohubDriver_WithRealTcpSimulator_TakesRoute_RaisesAlarmOnDrop_ReconnectsAndClearsAlarm()
    {
        await using var simulator = new VideohubTcpSimulator(port: 0, inputCount: 8, outputCount: 8);
        await simulator.StartListeningAsync();

        var transportOptions = new TcpTransportOptions("127.0.0.1", simulator.Port)
        {
            ConnectTimeout = TimeSpan.FromSeconds(1),
            ReadTimeout = TimeSpan.FromMilliseconds(250),
            WriteTimeout = TimeSpan.FromSeconds(1),
            ReconnectPolicy = new ExponentialBackoffOptions(
                InitialDelay: TimeSpan.FromMilliseconds(30),
                MaxDelay: TimeSpan.FromMilliseconds(150),
                Multiplier: 2.0,
                MaxAttempts: 5)
        };

        using var bus = new InMemoryEventBus();
        await using var transport = new TcpTransport(transportOptions);
        var device = new Device("vh-sim-tcp", "Simulated TCP Videohub", "VideoRouter", "Videohub", $"127.0.0.1:{simulator.Port}");

        await using var driver = new VideohubDriver(
            device,
            transport,
            bus,
            ackTimeout: TimeSpan.FromSeconds(2),
            reconnectDelay: TimeSpan.FromMilliseconds(50));

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var xptTakeTcs = new TaskCompletionSource<CrosspointChangedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        var alarmRaisedTcs = new TaskCompletionSource<AlarmRaisedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        var alarmClearedTcs = new TaskCompletionSource<AlarmClearedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);

        var stream = bus.SubscribeAllAsync(cts.Token);
        var eventReader = Task.Run(async () =>
        {
            await foreach (var evt in stream)
            {
                switch (evt)
                {
                    case CrosspointChangedEvent xpt when xpt.Crosspoint.DestinationIndex == 0 && xpt.Crosspoint.SourceIndex == 3:
                        xptTakeTcs.TrySetResult(xpt);
                        break;
                    case AlarmRaisedEvent raised when raised.Alarm.Code == "CONNECTION_LOST":
                        alarmRaisedTcs.TrySetResult(raised);
                        break;
                    case AlarmClearedEvent cleared when cleared.Alarm.Code == "CONNECTION_LOST":
                        alarmClearedTcs.TrySetResult(cleared);
                        break;
                }
            }
        }, cts.Token);

        await driver.StartAsync(cts.Token);

        // Wait for initial dump.
        var deadline = DateTimeOffset.UtcNow.AddSeconds(3);
        while (DateTimeOffset.UtcNow < deadline && (await driver.GetCrosspointsAsync(cts.Token)).Count < 8)
        {
            await Task.Delay(20, cts.Token);
        }

        Assert.Equal(8, (await driver.GetCrosspointsAsync(cts.Token)).Count);

        // Execute TakeAsync and verify CrosspointChangedEvent + simulator state.
        await driver.TakeAsync(destinationIndex: 0, sourceIndex: 3, cancellationToken: cts.Token);
        var xptEvent = await xptTakeTcs.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(3, xptEvent.Crosspoint.SourceIndex);
        Assert.Equal(3, simulator.GetRoutingSnapshot()[0]);

        // Drop TCP listener and clients -> AlarmRaisedEvent (CONNECTION_LOST).
        await simulator.StopListeningAndDropClientsAsync();
        var raisedEvent = await alarmRaisedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(AlarmSeverity.Critical, raisedEvent.Alarm.Severity);
        Assert.Equal(AlarmState.Active, raisedEvent.Alarm.State);

        // Resume listener on the same port -> automatic reconnect + AlarmClearedEvent.
        await simulator.StartListeningAsync(cts.Token);
        var clearedEvent = await alarmClearedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(AlarmState.Cleared, clearedEvent.Alarm.State);
        Assert.Equal(ConnectionState.Connected, driver.ConnectionState);

        // Verify routing works again after reconnection.
        await driver.TakeAsync(destinationIndex: 1, sourceIndex: 4, cancellationToken: cts.Token);
        deadline = DateTimeOffset.UtcNow.AddSeconds(3);
        while (DateTimeOffset.UtcNow < deadline && simulator.GetRoutingSnapshot()[1] != 4)
        {
            await Task.Delay(20, cts.Token);
        }
        Assert.Equal(4, simulator.GetRoutingSnapshot()[1]);

        await driver.StopAsync(cts.Token);
        await cts.CancelAsync();
        try { await eventReader; } catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task Simulator_BroadcastsRoutingUpdate_ToAllConnectedClients()
    {
        await using var simulator = new VideohubTcpSimulator(port: 0, inputCount: 8, outputCount: 8);
        await simulator.StartListeningAsync();

        using var client1 = new TcpClient();
        using var client2 = new TcpClient();
        await client1.ConnectAsync(IPAddress.Loopback, simulator.Port);
        await client2.ConnectAsync(IPAddress.Loopback, simulator.Port);

        await using var stream1 = client1.GetStream();
        await using var stream2 = client2.GetStream();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var buffer = new byte[4096];

        // Drain initial dumps until END PRELUDE: is seen on both clients.
        await ReadUntilContainsAsync(stream1, buffer, "END PRELUDE:", cts.Token);
        await ReadUntilContainsAsync(stream2, buffer, "END PRELUDE:", cts.Token);

        var command = Encoding.UTF8.GetBytes("VIDEO OUTPUT ROUTING:\n2 5\n\n");
        await stream1.WriteAsync(command, cts.Token);

        var client1Reply = await ReadUntilContainsAsync(stream1, buffer, "VIDEO OUTPUT ROUTING:\n2 5", cts.Token);
        var client2Reply = await ReadUntilContainsAsync(stream2, buffer, "VIDEO OUTPUT ROUTING:\n2 5", cts.Token);

        Assert.Contains("ACK", client1Reply, StringComparison.Ordinal);
        Assert.Contains("VIDEO OUTPUT ROUTING:\n2 5", client2Reply, StringComparison.Ordinal);
    }

    private static async Task<string> ReadUntilContainsAsync(
        NetworkStream stream,
        byte[] buffer,
        string marker,
        CancellationToken cancellationToken)
    {
        var sb = new StringBuilder();
        while (!sb.ToString().Contains(marker, StringComparison.Ordinal))
        {
            var read = await stream.ReadAsync(buffer, cancellationToken);
            if (read == 0)
            {
                throw new IOException("Stream closed before expected marker was received.");
            }
            sb.Append(Encoding.UTF8.GetString(buffer, 0, read));
        }
        return sb.ToString();
    }
}
