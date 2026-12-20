using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Core;
using Broadcast.Drivers.Snmp;
using Broadcast.Infrastructure.Messaging;
using Broadcast.Infrastructure.Scheduling;
using Broadcast.Protocols.Snmp;
using Broadcast.Tests.Fakes;

namespace Broadcast.Tests;

public sealed class SnmpGenericDriverTests
{
    private static string WindowsLhmProfilePath =>
        Path.Combine(AppContext.BaseDirectory, "profiles", "windows-lhm.json");

    private static Device CreateDevice() =>
        new("win-srv-1", "Playout Server 01", "BroadcastServer", "SNMP", "127.0.0.1:161", ProfileName: "windows-lhm");

    [Fact]
    public void Profile_WindowsLhm_LoadsAndValidatesSchema()
    {
        var json = File.ReadAllText(WindowsLhmProfilePath);
        var profile = SnmpProfileParser.Parse(json);

        Assert.Equal("windows-lhm", profile.ProfileId);
        Assert.Equal("BroadcastServer", profile.DeviceType);
        Assert.Equal("v2c", profile.EffectiveVersion);
        Assert.Equal(5, profile.PollIntervalSeconds);
        Assert.Equal(TimeSpan.FromSeconds(5), profile.EffectivePollInterval);
        Assert.Equal(4, profile.EffectiveMetrics.Count);

        var metrics = profile.EffectiveMetrics.ToDictionary(m => m.Id, StringComparer.Ordinal);
        Assert.Equal(SnmpQueryMode.Get, metrics["cpu_temp"].Mode);
        Assert.Equal(0.1, metrics["cpu_temp"].Scale);
        Assert.Equal("°C", metrics["cpu_temp"].Unit);
        Assert.NotNull(metrics["cpu_temp"].AlarmRule);

        Assert.Equal(SnmpQueryMode.Walk, metrics["fan_rpm"].Mode);
        Assert.NotNull(metrics["psu_health"].EnumMap);
        Assert.Equal("OK", metrics["psu_health"].EnumMap!["1"]);
        Assert.Equal("Warning", metrics["psu_health"].EnumMap!["2"]);
        Assert.Equal("Fault", metrics["psu_health"].EnumMap!["3"]);

        // Invalid version rejected.
        var badVersion = json.Replace("\"v2c\"", "\"v3\"", StringComparison.Ordinal);
        Assert.Throws<FormatException>(() => SnmpProfileParser.Parse(badVersion));

        // Non-positive pollIntervalSeconds rejected.
        var badInterval = json.Replace("\"pollIntervalSeconds\": 5", "\"pollIntervalSeconds\": 0", StringComparison.Ordinal);
        Assert.Throws<FormatException>(() => SnmpProfileParser.Parse(badInterval));
    }

    [Fact]
    public void Mapper_ScalesNumericValues_MapsEnums_WalksSubtree_AndEvaluatesAlarmRules()
    {
        var profile = SnmpProfileParser.Parse(File.ReadAllText(WindowsLhmProfilePath));
        var metrics = profile.EffectiveMetrics.ToDictionary(m => m.Id, StringComparer.Ordinal);
        var now = new DateTimeOffset(2026, 12, 20, 15, 0, 0, TimeSpan.Zero);

        var oidValues = new Dictionary<string, object?>
        {
            [metrics["cpu_temp"].Oid] = 785, // scaled 0.1 => 78.5 °C (> 75 => Warning)
            [metrics["cpu_load"].Oid] = 42.0, // healthy (< 95)
            [metrics["psu_health"].Oid] = 3, // enum => "Fault" (== 3 => Critical)
            [$"{metrics["fan_rpm"].Oid}.1"] = 1200, // healthy
            [$"{metrics["fan_rpm"].Oid}.2"] = 300 // < 500 => Warning
        };

        var result = SnmpProfileMapper.Map(profile, "win-srv-1", oidValues, now);
        var byId = result.Parameters.ToDictionary(p => p.Id, StringComparer.Ordinal);

        Assert.Equal(78.5, (double)byId["cpu_temp"].Value!, precision: 1);
        Assert.Equal("°C", byId["cpu_temp"].Unit);
        Assert.Equal(42.0, (double)byId["cpu_load"].Value!, precision: 1);
        Assert.Equal("Fault", byId["psu_health"].Value);
        Assert.Equal(1200L, byId["fan_rpm.1"].Value);
        Assert.Equal(300L, byId["fan_rpm.2"].Value);

        Assert.Equal(3, result.ActiveAlarms.Count);
        Assert.Contains(result.ActiveAlarms, a => a.Code == "CPU_TEMP_HIGH" && a.Severity == AlarmSeverity.Warning);
        Assert.Contains(result.ActiveAlarms, a => a.Code == "PSU_FAULT" && a.Severity == AlarmSeverity.Critical);
        Assert.Contains(result.ActiveAlarms, a => a.Id == "win-srv-1:fan_rpm.2" && a.Code == "FAN_RPM_LOW");

        // Verify healthy enum mappings too.
        oidValues[metrics["psu_health"].Oid] = 1;
        var okResult = SnmpProfileMapper.Map(profile, "win-srv-1", oidValues, now);
        Assert.Equal("OK", okResult.Parameters.Single(p => p.Id == "psu_health").Value);
        Assert.DoesNotContain(okResult.ActiveAlarms, a => a.Code == "PSU_FAULT");

        oidValues[metrics["psu_health"].Oid] = 2;
        var warnEnumResult = SnmpProfileMapper.Map(profile, "win-srv-1", oidValues, now);
        Assert.Equal("Warning", warnEnumResult.Parameters.Single(p => p.Id == "psu_health").Value);
    }

    [Fact]
    public async Task SnmpGenericDriver_SchedulesPollingWithPollingScheduler_AndPublishesFullEventLifecycle()
    {
        var profile = SnmpProfileParser.Parse(File.ReadAllText(WindowsLhmProfilePath));
        var metrics = profile.EffectiveMetrics.ToDictionary(m => m.Id, StringComparer.Ordinal);

        using var bus = new InMemoryEventBus();
        await using var transport = new FakeSnmpTransport();
        await using var scheduler = new PollingScheduler();

        await using var driver = SnmpGenericDriver.FromProfileFile(
            CreateDevice(),
            transport,
            WindowsLhmProfilePath,
            bus,
            scheduler,
            pollIntervalOverride: TimeSpan.FromMilliseconds(25));

        // Strict ISP check.
        IDeviceDriver baseRef = driver;
        Assert.IsAssignableFrom<IDeviceDriver>(baseRef);
        Assert.IsAssignableFrom<ITelemetryProvider>(baseRef);
        Assert.IsAssignableFrom<IAlarmSource>(baseRef);
        Assert.False(baseRef is IRouterControl);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var paramEvents = new List<ParameterChangedEvent>();
        var raisedEvents = new List<AlarmRaisedEvent>();
        var clearedEvents = new List<AlarmClearedEvent>();

        var allStream = bus.SubscribeAllAsync(cts.Token);
        var reader = Task.Run(async () =>
        {
            await foreach (var evt in allStream)
            {
                switch (evt)
                {
                    case ParameterChangedEvent p:
                        lock (paramEvents) paramEvents.Add(p);
                        break;
                    case AlarmRaisedEvent r:
                        lock (raisedEvents) raisedEvents.Add(r);
                        break;
                    case AlarmClearedEvent c:
                        lock (clearedEvents) clearedEvents.Add(c);
                        break;
                }
            }
        }, cts.Token);

        // Seed alarming values before StartAsync so the immediate poll raises alarms.
        transport.SetValue(metrics["cpu_temp"].Oid, 810, "Integer32");
        transport.SetValue(metrics["cpu_load"].Oid, 50.0, "Integer32");
        transport.SetValue(metrics["psu_health"].Oid, 3, "Integer32");
        transport.SetValue($"{metrics["fan_rpm"].Oid}.1", 1100, "Integer32");

        await driver.StartAsync(cts.Token);
        Assert.Contains("snmp:win-srv-1", scheduler.ActiveJobs);

        var deadline = DateTimeOffset.UtcNow.AddSeconds(3);
        while (DateTimeOffset.UtcNow < deadline && (await driver.GetActiveAlarmsAsync(cts.Token)).Count < 2)
        {
            await Task.Delay(15, cts.Token);
        }

        var active = await driver.GetActiveAlarmsAsync(cts.Token);
        Assert.Equal(2, active.Count);

        var psuAlarm = active.Single(a => a.Code == "PSU_FAULT");
        var acked = await driver.AcknowledgeAlarmAsync(psuAlarm.Id, "operator-1", cts.Token);
        Assert.Equal(AlarmState.Acked, acked.State);

        // Recover values -> scheduled polls emit AlarmClearedEvent.
        transport.SetValue(metrics["cpu_temp"].Oid, 550, "Integer32");
        transport.SetValue(metrics["psu_health"].Oid, 1, "Integer32");

        deadline = DateTimeOffset.UtcNow.AddSeconds(3);
        while (DateTimeOffset.UtcNow < deadline && (await driver.GetActiveAlarmsAsync(cts.Token)).Count > 0)
        {
            await Task.Delay(15, cts.Token);
        }

        await driver.StopAsync(cts.Token);
        Assert.DoesNotContain("snmp:win-srv-1", scheduler.ActiveJobs);

        await Task.Delay(40, cts.Token);
        await cts.CancelAsync();
        try { await reader; } catch (OperationCanceledException) { }

        lock (paramEvents) Assert.NotEmpty(paramEvents);
        lock (raisedEvents) Assert.Equal(2, raisedEvents.Count);
        lock (clearedEvents)
        {
            Assert.Equal(2, clearedEvents.Count);
            Assert.Contains(clearedEvents, e => e.Alarm.Code == "PSU_FAULT" && e.Alarm.AckedBy == "operator-1");
        }
    }
}
