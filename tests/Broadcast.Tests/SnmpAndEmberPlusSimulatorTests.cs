using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Broadcast.Contracts.Events;
using Broadcast.Core;
using Broadcast.Drivers.EmberPlus;
using Broadcast.Drivers.Snmp;
using Broadcast.Infrastructure.Messaging;
using Broadcast.Infrastructure.Profiles;
using Broadcast.Protocols.Snmp;
using Broadcast.Simulators;
using Broadcast.Simulators.Profiles;
using Broadcast.Transports;

namespace Broadcast.Tests;

public sealed class SnmpAndEmberPlusSimulatorTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private static string ProfilesDir => Path.Combine(AppContext.BaseDirectory, "profiles");

    [Fact]
    public async Task SnmpAgentSimulator_ServesProfileMetrics_ToRealSnmpGenericDriver()
    {
        var opts = new SnmpProfileOptions
        {
            ProfilePath = "ups-rfc1628.json",
            ProfilesDirectory = ProfilesDir,
            Community = "public"
        };

        await using var agent = new SnmpAgentSimulator(opts, port: 0, bindAddress: IPAddress.Parse("127.0.10.41"));
        await agent.StartListeningAsync();

        var profileLoader = new SnmpProfileLoader();
        var profile = profileLoader.LoadFromFile(Path.Combine(ProfilesDir, "ups-rfc1628.json"));
        var eventBus = new InMemoryEventBus();

        await using var transport = new SnmpTransport(new SnmpTransportOptions(
            Host: "127.0.10.41",
            Port: agent.Port,
            Community: "public",
            Version: SnmpProtocolVersion.V2c)
        {
            ConnectTimeout = TimeSpan.FromSeconds(2),
            ReadTimeout = TimeSpan.FromSeconds(2),
            WriteTimeout = TimeSpan.FromSeconds(2)
        });

        var device = new Device("ups-sim-1", "Lab UPS", "Ups", "SNMP", $"127.0.10.41:{agent.Port}", ProfileName: "ups-rfc1628");
        await using var driver = new SnmpGenericDriver(device, transport, profile, eventBus);
        await driver.StartAsync();

        var initialParams = await driver.PollParametersAsync();
        Assert.Contains(initialParams, p => p.Id == "ups_charge_remaining");

        // Mutate metric live on the SNMP agent -> real driver polls new value and raises UPS_CHARGE_LOW alarm.
        agent.SetMetricValue("ups_charge_remaining", 22);
        var updatedParams = await driver.PollParametersAsync();
        var chargeParam = updatedParams.Single(p => p.Id == "ups_charge_remaining");
        Assert.Equal(22, Convert.ToInt32(chargeParam.Value));

        var alarms = await driver.GetActiveAlarmsAsync();
        Assert.Contains(alarms, a => a.Code == "UPS_CHARGE_LOW");

        var wire = agent.WireLog.GetEntries(sinceSeq: 0, limit: 50);
        Assert.Contains(wire, e => e.Direction == "RX");
        Assert.Contains(wire, e => e.Direction == "TX");
    }

    [Fact]
    public async Task SnmpAgentSimulator_ServesWalkTable_ForSfpProbeProfile()
    {
        var opts = new SnmpProfileOptions
        {
            ProfilePath = "lab-sdi-sfp-probe.json",
            ProfilesDirectory = ProfilesDir,
            Community = "public",
            WalkRowCount = 4
        };

        await using var agent = new SnmpAgentSimulator(opts, port: 0, bindAddress: IPAddress.Parse("127.0.10.41"));
        await agent.StartListeningAsync();

        var profile = new SnmpProfileLoader().LoadFromFile(Path.Combine(ProfilesDir, "lab-sdi-sfp-probe.json"));
        var rxMetric = profile.EffectiveMetrics.Single(m => m.Id == "optical_rx_power");

        await using var transport = new SnmpTransport(new SnmpTransportOptions(
            Host: "127.0.10.41",
            Port: agent.Port,
            Community: "public",
            Version: SnmpProtocolVersion.V2c)
        {
            ReadTimeout = TimeSpan.FromSeconds(2)
        });
        await transport.ConnectAsync();

        var walked = await transport.WalkAsync(rxMetric.Oid);
        Assert.Equal(4, walked.Count);
        Assert.All(walked, v => Assert.StartsWith(rxMetric.Oid + ".", v.Oid));
    }

    [Fact]
    public async Task SnmpAgentSimulator_SendsRealV2cTrap_ReceivedBySnmpTrapTransport()
    {
        await using var trapReceiver = new SnmpTrapTransport(new SnmpTrapTransportOptions(
            Port: 0,
            BindAddress: "127.0.0.1",
            AllowedCommunities: ["public"]));

        var opts = new SnmpProfileOptions
        {
            ProfilePath = "ups-rfc1628.json",
            ProfilesDirectory = ProfilesDir,
            Community = "public",
            TrapTargetHost = "127.0.0.1",
            TrapTargetPort = trapReceiver.BoundPort
        };

        await using var agent = new SnmpAgentSimulator(opts, port: 0, bindAddress: IPAddress.Parse("127.0.10.41"));
        await agent.StartListeningAsync();

        var profile = new SnmpProfileLoader().LoadFromFile(Path.Combine(ProfilesDir, "ups-rfc1628.json"));

        using var receiveCts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var receiveTask = Task.Run(async () =>
        {
            await foreach (var rawTrap in trapReceiver.ReceiveAllAsync(receiveCts.Token))
            {
                return rawTrap;
            }
            return null;
        });

        await Task.Delay(50);
        await agent.SendTrapAsync("UPS_TRAP_ON_BATTERY");

        var received = await receiveTask;
        Assert.NotNull(received);

        var mapped = SnmpTrapMapper.Map(profile, "ups-sim-1", received!.TrapOid, received.Variables, received.ReceivedAt);
        Assert.True(mapped.Matched);
        Assert.NotNull(mapped.RaisedAlarm);
        Assert.Equal("UPS_TRAP_ON_BATTERY", mapped.RaisedAlarm!.Code);

        var wire = agent.WireLog.GetEntries(sinceSeq: 0, limit: 20);
        Assert.Contains(wire, e => e.Direction == "TX" && e.Summary.Contains("TRAP", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task SnmpAgentSimulator_RespectsFaultInjector_TimeoutAndPacketLoss()
    {
        var opts = new SnmpProfileOptions
        {
            ProfilePath = "ups-rfc1628.json",
            ProfilesDirectory = ProfilesDir,
            Community = "public"
        };

        await using var agent = new SnmpAgentSimulator(opts, port: 0, bindAddress: IPAddress.Parse("127.0.10.41"));
        await agent.StartListeningAsync();
        agent.Faults.SetTimeoutNoAck(true);

        var profile = new SnmpProfileLoader().LoadFromFile(Path.Combine(ProfilesDir, "ups-rfc1628.json"));
        var targetOid = profile.EffectiveMetrics.First().Oid;

        await using var transport = new SnmpTransport(new SnmpTransportOptions(
            Host: "127.0.10.41",
            Port: agent.Port,
            Community: "public",
            Version: SnmpProtocolVersion.V2c)
        {
            ConnectTimeout = TimeSpan.FromSeconds(1),
            ReadTimeout = TimeSpan.FromMilliseconds(300),
            WriteTimeout = TimeSpan.FromSeconds(1)
        });
        await transport.ConnectAsync();

        await Assert.ThrowsAnyAsync<Exception>(() => transport.GetAsync([targetOid]));
        Assert.Contains(agent.WireLog.GetEntries(0, 50), e => e.Direction == "FAULT");
    }

    [Fact]
    public async Task EmberPlusTcpSimulator_ServesGlowDirectory_AndPushesUpdates_ToRealEmberPlusDriver()
    {
        await using var sim = new EmberPlusTcpSimulator(
            new EmberPlusProfileOptions
            {
                RootIdentifier = "StudioRouter",
                RootDescription = "Lab Ember+ Device",
                Parameters =
                [
                    new EmberPlusParameterSeed([1, 1], "name", "Device Name", "Lab Console"),
                    new EmberPlusParameterSeed([1, 2], "cpu_temp", "CPU Temperature", 52.0, "C")
                ]
            },
            port: 0,
            bindAddress: IPAddress.Parse("127.0.10.42"));
        await sim.StartListeningAsync();

        var eventBus = new InMemoryEventBus();
        var updatedTcs = new TaskCompletionSource<ParameterChangedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var subCts = new CancellationTokenSource();
        var subTask = Task.Run(async () =>
        {
            await foreach (var evt in eventBus.SubscribeAsync<ParameterChangedEvent>(subCts.Token))
            {
                if (evt.Parameter.Id == "1.2" && evt.Parameter.Value is double d && Math.Abs(d - 68.5) < 0.01)
                {
                    updatedTcs.TrySetResult(evt);
                }
            }
        });

        await using var transport = new TcpTransport(new TcpTransportOptions("127.0.10.42", sim.Port)
        {
            ConnectTimeout = TimeSpan.FromSeconds(2),
            ReadTimeout = TimeSpan.FromSeconds(5),
            WriteTimeout = TimeSpan.FromSeconds(2)
        });

        var device = new Device("ember-1", "Lab Ember+", "EmberPlusDevice", "EmberPlus", $"127.0.10.42:{sim.Port}");
        await using var driver = new EmberPlusDriver(device, transport, eventBus);
        await driver.StartAsync();

        await WaitUntilAsync(async () =>
        {
            var parms = await driver.PollParametersAsync();
            return parms.Any(p => p.Id == "1.1") && parms.Any(p => p.Id == "1.2");
        });

        await sim.SetParameterAsync("1.2", 68.5);
        var changedEvt = await updatedTcs.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(68.5, Convert.ToDouble(changedEvt.Parameter.Value));

        var wire = sim.WireLog.GetEntries(0, 50);
        Assert.Contains(wire, e => e.Direction == "RX");
        Assert.Contains(wire, e => e.Direction == "TX");

        await subCts.CancelAsync();
        try { await subTask; } catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task DaemonHttpControl_ProvisionsSnmpAndEmberPlus_AndExecutesActions()
    {
        await using var manager = SimulatorHostManager.CreateEmpty();
        await using var control = new SimulatorControlHttpServer(manager, port: 0, IPAddress.Loopback);
        await control.StartAsync();

        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{control.Port}") };

        // Provision SNMP Agent.
        var snmpCreate = await http.PostAsJsonAsync("/control/instances", new
        {
            id = "snmp-ups-1",
            protocol = "Snmp",
            bindAddress = "127.0.10.43",
            port = 0,
            options = new { profilePath = "ups-rfc1628.json", profilesDirectory = ProfilesDir, community = "public" }
        }, JsonOptions);
        Assert.Equal(HttpStatusCode.Created, snmpCreate.StatusCode);

        var setMetricResp = await http.PostAsJsonAsync("/control/instances/snmp-ups-1/action", new
        {
            action = "set_metric",
            metricId = "ups_charge_remaining",
            value = 42
        });
        Assert.Equal(HttpStatusCode.OK, setMetricResp.StatusCode);

        var snmpState = await http.GetFromJsonAsync<JsonElement>("/control/instances/snmp-ups-1/state");
        Assert.Equal("Snmp", snmpState.GetProperty("protocol").GetString());
        Assert.Contains(
            snmpState.GetProperty("metrics").EnumerateArray(),
            m => m.GetProperty("id").GetString() == "ups_charge_remaining" && m.GetProperty("value").GetInt32() == 42);

        // Provision Ember+.
        var emberCreate = await http.PostAsJsonAsync("/control/instances", new
        {
            id = "ember-sim-1",
            protocol = "EmberPlus",
            bindAddress = "127.0.10.44",
            port = 0
        }, JsonOptions);
        Assert.Equal(HttpStatusCode.Created, emberCreate.StatusCode);

        var setParamResp = await http.PostAsJsonAsync("/control/instances/ember-sim-1/action", new
        {
            action = "set_parameter",
            path = "1.2",
            value = 77.5
        });
        Assert.Equal(HttpStatusCode.OK, setParamResp.StatusCode);

        var emberState = await http.GetFromJsonAsync<JsonElement>("/control/instances/ember-sim-1/state");
        Assert.Equal("EmberPlus", emberState.GetProperty("protocol").GetString());
        Assert.Contains(
            emberState.GetProperty("parameters").EnumerateArray(),
            p => p.GetProperty("path").GetString() == "1.2" && Math.Abs(p.GetProperty("value").GetDouble() - 77.5) < 0.01);

        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/control/instances/snmp-ups-1/wire-log")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/control/instances/ember-sim-1/wire-log")).StatusCode);
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> predicate, int timeoutMs = 3000)
    {
        var deadline = DateTimeOffset.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (await predicate())
            {
                return;
            }
            await Task.Delay(25);
        }

        Assert.Fail("Condition not met within timeout.");
    }
}
