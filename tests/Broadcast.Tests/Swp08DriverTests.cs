using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Core;
using Broadcast.Drivers.Swp08;
using Broadcast.Infrastructure.Messaging;
using Broadcast.Protocols.Swp08;
using Broadcast.Tests.Fakes;

namespace Broadcast.Tests;

public sealed class Swp08DriverTests
{
    private static Device CreateDevice() =>
        new("swp-1", "Pro-Bel Router", "VideoRouter", "Swp08", "127.0.0.1:8910");

    [Fact]
    public void Driver_ExposesOnlyExpectedCapabilities()
    {
        using var bus = new InMemoryEventBus();
        var transport = new FakeTransport();
        IDeviceDriver driver = new Swp08Driver(CreateDevice(), transport, bus);

        Assert.IsAssignableFrom<IDeviceDriver>(driver);
        Assert.IsAssignableFrom<IRouterControl>(driver);
        Assert.False(driver is ITelemetryProvider);
        Assert.False(driver is IAlarmSource);
    }

    [Fact]
    public async Task TakeAsync_SendsStuffedCrosspointConnect_AndTallyPublishesCrosspointChangedEvent()
    {
        using var bus = new InMemoryEventBus();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var codec = new Swp08Codec();

        var xptReceived = new TaskCompletionSource<CrosspointChangedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stream = bus.SubscribeAsync<CrosspointChangedEvent>(cts.Token);
        var reader = Task.Run(async () =>
        {
            await foreach (var evt in stream)
            {
                xptReceived.TrySetResult(evt);
                break;
            }
        }, cts.Token);

        await using var transport = new FakeTransport();
        transport.OnSendAsync = (bytes, _) =>
        {
            // Verify wire frame contains stuffed destination 16 (0x10 0x10).
            Assert.Equal([0x10, 0x02, 0x02, 0x00, 0x00, 0x10, 0x10, 0x05, 0x05, 0xE4, 0x10, 0x03], bytes);

            var reply = codec.Encode(new Swp08CrosspointTallyMessage(0, 0, 16, 5)).ToArray()
                .Concat(codec.Encode(new Swp08AckMessage()).ToArray())
                .ToArray();
            transport.EnqueueIncoming(reply);
            return Task.CompletedTask;
        };

        await using var driver = new Swp08Driver(CreateDevice(), transport, bus, codec, inputCount: 32, outputCount: 32);
        await driver.StartAsync(cts.Token);

        var routed = await driver.TakeAsync(destinationIndex: 16, sourceIndex: 5, level: "Video", cancellationToken: cts.Token);
        Assert.Equal(16, routed.DestinationIndex);
        Assert.Equal(5, routed.SourceIndex);

        var evt = await xptReceived.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal("swp-1", evt.DeviceId);
        Assert.Equal(16, evt.Crosspoint.DestinationIndex);
        Assert.Equal(5, evt.Crosspoint.SourceIndex);

        var snapshot = await driver.GetCrosspointsAsync(cts.Token);
        Assert.Contains(snapshot, c => c.DestinationIndex == 16 && c.SourceIndex == 5);

        await reader;
    }

    [Fact]
    public async Task TakeAsync_WhenDeviceRespondsNak_ThrowsInvalidOperationException()
    {
        using var bus = new InMemoryEventBus();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var codec = new Swp08Codec();

        await using var transport = new FakeTransport();
        transport.OnSendAsync = (_, _) =>
        {
            transport.EnqueueIncoming(codec.Encode(new Swp08NakMessage()).ToArray());
            return Task.CompletedTask;
        };

        await using var driver = new Swp08Driver(CreateDevice(), transport, bus, codec);
        await driver.StartAsync(cts.Token);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            driver.TakeAsync(0, 1, "Video", cts.Token));
        Assert.Contains("NAK", ex.Message, StringComparison.OrdinalIgnoreCase);
    }
}
