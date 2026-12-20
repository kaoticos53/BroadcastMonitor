using Broadcast.Contracts.Events;
using Broadcast.Core;
using Broadcast.Infrastructure.Messaging;

namespace Broadcast.Tests;

public sealed class InMemoryEventBusTests
{
    [Fact]
    public async Task PublishAndSubscribe_DeliversTypedEventAsynchronously()
    {
        using var bus = new InMemoryEventBus();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        var received = new List<ParameterChangedEvent>();
        var stream = bus.SubscribeAsync<ParameterChangedEvent>(cts.Token);

        var subscriberTask = Task.Run(async () =>
        {
            await foreach (var evt in stream)
            {
                received.Add(evt);
                break;
            }
        }, cts.Token);

        var timestamp = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
        var parameter = new Parameter("dev-1", "temp", "Temperature", 42.5, timestamp, "°C");
        var expected = new ParameterChangedEvent("dev-1", parameter, timestamp);

        await bus.PublishAsync(expected, cts.Token);

        await subscriberTask;
        Assert.Single(received);
        Assert.Equal(expected, received[0]);
    }

    [Fact]
    public async Task Publish_FansOutToMultipleSubscribers_AndFiltersByType()
    {
        using var bus = new InMemoryEventBus();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        var paramStream1 = bus.SubscribeAsync<ParameterChangedEvent>(cts.Token);
        var paramStream2 = bus.SubscribeAsync<ParameterChangedEvent>(cts.Token);
        var alarmStream = bus.SubscribeAsync<AlarmRaisedEvent>(cts.Token);
        var allStream = bus.SubscribeAllAsync(cts.Token);

        var paramReceived1 = new List<ParameterChangedEvent>();
        var paramReceived2 = new List<ParameterChangedEvent>();
        var alarmReceived = new List<AlarmRaisedEvent>();
        var allReceived = new List<IDomainEvent>();

        var t1 = ReadCountAsync(paramStream1, 1, paramReceived1);
        var t2 = ReadCountAsync(paramStream2, 1, paramReceived2);
        var t3 = ReadCountAsync(alarmStream, 1, alarmReceived);
        var t4 = ReadCountAsync(allStream, 2, allReceived);

        var now = DateTimeOffset.UtcNow;
        var paramEvent = new ParameterChangedEvent(
            "router-1",
            new Parameter("router-1", "psu-1", "PSU 1 Voltage", 12.1, now, "V"),
            now);

        var alarm = Alarm.Raise("alm-1", "router-1", "PSU_FAIL", AlarmSeverity.Warning, "PSU 1 warning", now);
        var alarmEvent = new AlarmRaisedEvent("router-1", alarm, now);

        await bus.PublishAsync(paramEvent, cts.Token);
        await bus.PublishAsync(alarmEvent, cts.Token);

        await Task.WhenAll(t1, t2, t3, t4);

        Assert.Single(paramReceived1);
        Assert.Equal(paramEvent, paramReceived1[0]);
        Assert.Single(paramReceived2);
        Assert.Equal(paramEvent, paramReceived2[0]);
        Assert.Single(alarmReceived);
        Assert.Equal(alarmEvent, alarmReceived[0]);
        Assert.Equal(2, allReceived.Count);
        Assert.Contains(paramEvent, allReceived);
        Assert.Contains(alarmEvent, allReceived);
    }

    [Fact]
    public async Task Subscribe_WhenCancelled_CompletesCleanlyAndUnregisters()
    {
        using var bus = new InMemoryEventBus();
        using var cts = new CancellationTokenSource();

        var stream = bus.SubscribeAsync<ConnectionStateChangedEvent>(cts.Token);

        var enumerationTask = Task.Run(async () =>
        {
            await foreach (var _ in stream)
            {
            }
        });

        await cts.CancelAsync();

        var completedTask = await Task.WhenAny(enumerationTask, Task.Delay(TimeSpan.FromSeconds(3)));
        Assert.Same(enumerationTask, completedTask);

        try
        {
            await enumerationTask;
        }
        catch (OperationCanceledException)
        {
            // Clean cancellation is expected.
        }

        // Publishing after cancellation should still succeed without errors.
        var evt = new ConnectionStateChangedEvent(
            "dev-1",
            ConnectionState.Disconnected,
            ConnectionState.Connected,
            DateTimeOffset.UtcNow);
        await bus.PublishAsync(evt);
    }

    [Fact]
    public async Task Publish_UnderConcurrentProducersAndSmallChannelCapacity_DeliversAllEvents()
    {
        const int producerCount = 4;
        const int eventsPerProducer = 50;
        const int totalExpected = producerCount * eventsPerProducer;

        using var bus = new InMemoryEventBus(subscriberChannelCapacity: 8);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        var received = new List<ParameterChangedEvent>(totalExpected);
        var stream = bus.SubscribeAsync<ParameterChangedEvent>(cts.Token);

        var consumerTask = ReadCountAsync(stream, totalExpected, received);
        var now = DateTimeOffset.UtcNow;

        var producers = Enumerable.Range(0, producerCount)
            .Select(p => Task.Run(async () =>
            {
                for (var i = 0; i < eventsPerProducer; i++)
                {
                    var param = new Parameter($"dev-{p}", $"p-{i}", $"Param {i}", i, now);
                    await bus.PublishAsync(new ParameterChangedEvent($"dev-{p}", param, now), cts.Token);
                }
            }, cts.Token))
            .ToArray();

        await Task.WhenAll(producers);
        await consumerTask;

        Assert.Equal(totalExpected, received.Count);
    }

    private static async Task ReadCountAsync<T>(IAsyncEnumerable<T> stream, int count, List<T> target)
    {
        await foreach (var item in stream)
        {
            target.Add(item);
            if (target.Count >= count)
            {
                break;
            }
        }
    }
}
