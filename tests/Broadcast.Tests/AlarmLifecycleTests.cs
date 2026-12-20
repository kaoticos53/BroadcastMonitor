using Broadcast.Contracts.Events;
using Broadcast.Core;
using Broadcast.Infrastructure.Messaging;

namespace Broadcast.Tests;

public sealed class AlarmLifecycleTests
{
    [Fact]
    public void AlarmLifecycle_ActiveToAckedToCleared_TransitionsAndPreservesAuditFields()
    {
        var raisedAt = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);
        var ackedAt = raisedAt.AddMinutes(2);
        var clearedAt = raisedAt.AddMinutes(5);

        var active = Alarm.Raise(
            id: "alm-100",
            deviceId: "mv-1",
            code: "SIGNAL_LOSS",
            severity: AlarmSeverity.Critical,
            message: "Input 3 lost SDI carrier",
            raisedAt: raisedAt);

        Assert.Equal(AlarmState.Active, active.State);
        Assert.Equal(AlarmSeverity.Critical, active.Severity);
        Assert.Equal(raisedAt, active.RaisedAt);
        Assert.Null(active.AckedAt);
        Assert.Null(active.AckedBy);
        Assert.Null(active.ClearedAt);

        var acked = active.Acknowledge(acknowledgedBy: "operator-1", ackedAt: ackedAt);

        Assert.Equal(AlarmState.Acked, acked.State);
        Assert.Equal(ackedAt, acked.AckedAt);
        Assert.Equal("operator-1", acked.AckedBy);
        Assert.Null(acked.ClearedAt);
        // Original record remains immutable.
        Assert.Equal(AlarmState.Active, active.State);
        Assert.Null(active.AckedAt);

        var cleared = acked.Clear(clearedAt: clearedAt);

        Assert.Equal(AlarmState.Cleared, cleared.State);
        Assert.Equal(raisedAt, cleared.RaisedAt);
        Assert.Equal(ackedAt, cleared.AckedAt);
        Assert.Equal("operator-1", cleared.AckedBy);
        Assert.Equal(clearedAt, cleared.ClearedAt);
        // Previous record remains immutable.
        Assert.Equal(AlarmState.Acked, acked.State);
        Assert.Null(acked.ClearedAt);
    }

    [Fact]
    public void AlarmLifecycle_InvalidTransitions_ThrowInvalidOperationException()
    {
        var active = Alarm.Raise("alm-101", "mv-1", "FAN_FAIL", AlarmSeverity.Warning, "Fan RPM low");
        var acked = active.Acknowledge("operator-1");
        var cleared = acked.Clear();

        Assert.Throws<InvalidOperationException>(() => acked.Acknowledge("operator-2"));
        Assert.Throws<InvalidOperationException>(() => cleared.Acknowledge("operator-2"));
        Assert.Throws<InvalidOperationException>(() => cleared.Clear());
    }

    [Fact]
    public async Task AlarmLifecycle_PublishesRaisedAndClearedEventsThroughEventBus()
    {
        using var bus = new InMemoryEventBus();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        var raisedStream = bus.SubscribeAsync<AlarmRaisedEvent>(cts.Token);
        var clearedStream = bus.SubscribeAsync<AlarmClearedEvent>(cts.Token);

        var raisedEvents = new List<AlarmRaisedEvent>();
        var clearedEvents = new List<AlarmClearedEvent>();

        var raisedReader = Task.Run(async () =>
        {
            await foreach (var evt in raisedStream)
            {
                raisedEvents.Add(evt);
                break;
            }
        }, cts.Token);

        var clearedReader = Task.Run(async () =>
        {
            await foreach (var evt in clearedStream)
            {
                clearedEvents.Add(evt);
                break;
            }
        }, cts.Token);

        var active = Alarm.Raise("alm-102", "srv-1", "DISK_WARN", AlarmSeverity.Warning, "Disk usage > 85%");
        await bus.PublishAsync(new AlarmRaisedEvent(active.DeviceId, active, active.RaisedAt), cts.Token);

        var acked = active.Acknowledge("operator-1");
        var cleared = acked.Clear();
        await bus.PublishAsync(new AlarmClearedEvent(cleared.DeviceId, cleared, cleared.ClearedAt!.Value), cts.Token);

        await Task.WhenAll(raisedReader, clearedReader);

        Assert.Single(raisedEvents);
        Assert.Equal(AlarmState.Active, raisedEvents[0].Alarm.State);
        Assert.Single(clearedEvents);
        Assert.Equal(AlarmState.Cleared, clearedEvents[0].Alarm.State);
        Assert.Equal("operator-1", clearedEvents[0].Alarm.AckedBy);
    }
}
