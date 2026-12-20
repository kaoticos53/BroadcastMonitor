using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Core;
using Broadcast.Drivers.Snmp;
using Broadcast.Infrastructure.Messaging;
using Broadcast.Infrastructure.Profiles;
using Broadcast.Infrastructure.Scheduling;
using Broadcast.Protocols.Snmp;
using Broadcast.Tests.Fakes;

namespace Broadcast.Tests;

public sealed class SnmpDeviceDriverTests
{
    private static SnmpProfile LoadGenericProfile()
    {
        var loader = new SnmpProfileLoader();
        var path = Path.Combine(AppContext.BaseDirectory, "profiles", "generic-mib2.json");
        return loader.LoadFromFile(path);
    }

    private static Device CreateDevice() =>
        new("snmp-1", "Generic MIB-II Device", "GenericSnmp", "SNMP", "127.0.0.1:161", ProfileName: "generic-mib2");

    [Fact]
    public void Driver_ExposesOnlyExpectedCapabilities()
    {
        var profile = LoadGenericProfile();
        using var bus = new InMemoryEventBus();
        var transport = new FakeSnmpTransport();
        IDeviceDriver driver = new SnmpDeviceDriver(CreateDevice(), transport, profile, bus);

        Assert.IsAssignableFrom<IDeviceDriver>(driver);
        Assert.IsAssignableFrom<ITelemetryProvider>(driver);
        Assert.IsAssignableFrom<IAlarmSource>(driver);
        Assert.False(driver is IRouterControl);
    }

    [Fact]
    public async Task Driver_PollReconcilesParametersAndFullAlarmLifecycle()
    {
        var profile = LoadGenericProfile();
        var paramById = profile.EffectiveParameters.ToDictionary(p => p.Id, StringComparer.Ordinal);

        using var bus = new InMemoryEventBus();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        var paramEvents = new List<ParameterChangedEvent>();
        var raisedEvents = new List<AlarmRaisedEvent>();
        var clearedEvents = new List<AlarmClearedEvent>();

        var allStream = bus.SubscribeAllAsync(cts.Token);
        var eventReader = Task.Run(async () =>
        {
            await foreach (var evt in allStream)
            {
                switch (evt)
                {
                    case ParameterChangedEvent p:
                        paramEvents.Add(p);
                        break;
                    case AlarmRaisedEvent r:
                        raisedEvents.Add(r);
                        break;
                    case AlarmClearedEvent c:
                        clearedEvents.Add(c);
                        break;
                }
            }
        }, cts.Token);

        await using var transport = new FakeSnmpTransport();
        await using var driver = new SnmpDeviceDriver(CreateDevice(), transport, profile, bus);
        await driver.StartAsync(cts.Token);

        // 1. Initial healthy poll.
        transport.SetValue(paramById["sysDescr"].Oid, "Router Chassis", "OctetString");
        transport.SetValue(paramById["sysUpTime"].Oid, 6000u, "TimeTicks");
        transport.SetValue(paramById["sysName"].Oid, "core-snmp-01", "OctetString");
        transport.SetValue(paramById["ifNumber"].Oid, 2, "Integer32");
        transport.SetValue(paramById["ifOperStatus1"].Oid, 1, "Integer32");

        var firstPoll = await driver.PollParametersAsync(cts.Token);
        Assert.Equal(5, firstPoll.Count);
        Assert.Empty(await driver.GetActiveAlarmsAsync(cts.Token));

        // 2. Value drops to 0 -> triggers declarative alarm.
        transport.SetValue(paramById["ifNumber"].Oid, 0, "Integer32");
        await driver.PollParametersAsync(cts.Token);

        var activeAlarms = await driver.GetActiveAlarmsAsync(cts.Token);
        var raised = Assert.Single(activeAlarms);
        Assert.Equal(AlarmState.Active, raised.State);
        Assert.Equal("NO_INTERFACES", raised.Code);

        // 3. Operator acknowledges the alarm; subsequent poll must preserve Acked state.
        var acked = await driver.AcknowledgeAlarmAsync(raised.Id, "operator-1", cts.Token);
        Assert.Equal(AlarmState.Acked, acked.State);

        await driver.PollParametersAsync(cts.Token);
        var stillActive = Assert.Single(await driver.GetActiveAlarmsAsync(cts.Token));
        Assert.Equal(AlarmState.Acked, stillActive.State);

        // 4. Value recovers -> alarm clears and AlarmClearedEvent is emitted.
        transport.SetValue(paramById["ifNumber"].Oid, 2, "Integer32");
        await driver.PollParametersAsync(cts.Token);
        Assert.Empty(await driver.GetActiveAlarmsAsync(cts.Token));

        // Give event reader a moment to drain buffered events.
        await Task.Delay(50, cts.Token);
        await cts.CancelAsync();

        try
        {
            await eventReader;
        }
        catch (OperationCanceledException)
        {
        }

        Assert.NotEmpty(paramEvents);
        Assert.Single(raisedEvents);
        var clearedEvt = Assert.Single(clearedEvents);
        Assert.Equal(AlarmState.Cleared, clearedEvt.Alarm.State);
        Assert.Equal("operator-1", clearedEvt.Alarm.AckedBy);
    }

    [Fact]
    public async Task Driver_IntegratesWithPollingScheduler()
    {
        var profile = LoadGenericProfile();
        var paramById = profile.EffectiveParameters.ToDictionary(p => p.Id, StringComparer.Ordinal);

        using var bus = new InMemoryEventBus();
        await using var transport = new FakeSnmpTransport();
        transport.SetValue(paramById["sysName"].Oid, "scheduled-node", "OctetString");

        await using var driver = new SnmpDeviceDriver(CreateDevice(), transport, profile, bus);
        await driver.StartAsync();

        await using var scheduler = new PollingScheduler();
        scheduler.StartTelemetryPolling("snmp-1", driver, TimeSpan.FromMilliseconds(25), runImmediately: true);

        var deadline = DateTimeOffset.UtcNow.AddSeconds(3);
        while (DateTimeOffset.UtcNow < deadline && transport.RequestedOidBatches.Count < 3)
        {
            await Task.Delay(15);
        }

        await scheduler.StopAllAsync();
        Assert.True(transport.RequestedOidBatches.Count >= 3);
    }
}
