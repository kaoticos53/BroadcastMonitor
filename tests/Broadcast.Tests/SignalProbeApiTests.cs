using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Broadcast.Api.Hubs;
using Broadcast.Api.Models;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Core;
using Broadcast.Drivers.Simulation;
using Broadcast.Infrastructure.Messaging;
using Broadcast.Infrastructure.Runtime;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

namespace Broadcast.Tests;

public sealed class SignalProbeApiTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task SimulatedSignalSourceDriver_SatisfiesIsp_AndRaisesClearsLosAndSyncAlarms()
    {
        var bus = new InMemoryEventBus();
        var device = new Device(
            "cam-test",
            "Test Camera 1",
            "SignalSource",
            "Simulated",
            "simulated:0",
            Metadata: new Dictionary<string, string>
            {
                ["signalName"] = "CAM 1 Test",
                ["videoFormat"] = "1080p50",
                ["mediaLabel"] = "3G-SDI"
            });

        await using var driver = new SimulatedSignalSourceDriver(device, bus);

        IDeviceDriver asDriver = driver;
        Assert.IsAssignableFrom<ISignalSourceProvider>(asDriver);
        Assert.IsAssignableFrom<ITelemetryProvider>(asDriver);
        Assert.IsAssignableFrom<IAlarmSource>(asDriver);
        Assert.False(asDriver is IRouterControl);
        Assert.False(asDriver is ISwitcherControl);

        var caps = InMemoryDeviceRegistry.ResolveCapabilities(driver);
        Assert.Contains("SignalSourceProvider", caps);
        Assert.Contains("TelemetryProvider", caps);
        Assert.Contains("AlarmSource", caps);

        await driver.StartAsync();
        var initial = await driver.GetOutputEssencesAsync();
        Assert.Single(initial);
        Assert.Equal(SignalPresence.Present, initial[0].Presence);
        Assert.True(initial[0].SyncLocked);
        Assert.Empty(await driver.GetActiveAlarmsAsync());

        // Trigger LOS + Sync lost
        var los = await driver.SetSimulatedSignalStateAsync(0, SignalPresence.LossOfSignal, syncLocked: false);
        Assert.Equal(SignalPresence.LossOfSignal, los.Presence);
        Assert.False(los.SyncLocked);

        var alarms = await driver.GetActiveAlarmsAsync();
        Assert.Contains(alarms, a => a.Code == "SIGNAL_LOS" && a.Severity == AlarmSeverity.Critical);
        Assert.Contains(alarms, a => a.Code == "SYNC_LOST" && a.Severity == AlarmSeverity.Warning);

        // Restore healthy signal
        var restored = await driver.SetSimulatedSignalStateAsync(0, SignalPresence.Present, syncLocked: true);
        Assert.Equal(SignalPresence.Present, restored.Presence);
        Assert.True(restored.SyncLocked);
        Assert.Empty(await driver.GetActiveAlarmsAsync());
    }

    [Fact]
    public async Task SignalProbeEndpoints_WorkEndToEnd_WithSignalR_Audit_AndRbac()
    {
        await using var factory = new BroadcastApiFactory(enableSimulation: true);
        await factory.InitializeAsync();
        using var client = factory.CreateClient();

        var losEventTcs = new TaskCompletionSource<SignalEssenceChangedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var hub = new HubConnectionBuilder()
            .WithUrl(new Uri(client.BaseAddress!, "/hubs/monitoring"), options =>
            {
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
            })
            .AddJsonProtocol(options =>
            {
                options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter());
            })
            .Build();

        hub.On<SignalEssenceChangedEvent>(MonitoringHubEvents.SignalEssenceChanged, ev =>
        {
            if (ev.DeviceId == "cam-api-1" && ev.Essence.Presence == SignalPresence.LossOfSignal)
            {
                losEventTcs.TrySetResult(ev);
            }
        });
        await hub.StartAsync();

        // Register virtual signal source via Config API
        var createRes = await client.PostAsJsonAsync(
            "/api/config/devices",
            new DeviceConfigurationRequest(
                Id: "cam-api-1",
                Name: "Studio Cam 1",
                DriverType: "SimulatedSignalSource",
                Host: "simulated",
                Port: 0,
                Enabled: true,
                SettingsJson: """{"signalName":"CAM 1 Live","videoFormat":"1080p50","mediaLabel":"3G-SDI"}"""),
            JsonOptions);
        Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);

        // Save topology linking cam-api-1 -> sim-router-1 -> sim-server-1
        var topoRes = await client.PutAsJsonAsync(
            "/api/topology",
            new SaveTopologyRequest(
                Nodes:
                [
                    new TopologyNodePosition("cam-api-1", 0, 0),
                    new TopologyNodePosition("sim-router-1", 300, 0),
                    new TopologyNodePosition("sim-server-1", 600, 0)
                ],
                Edges:
                [
                    new TopologyEdge("e-cam-rtr", "cam-api-1", "sim-router-1", "CAM 1", SignalType.Sdi, 0, 0, "Video"),
                    new TopologyEdge("e-rtr-srv", "sim-router-1", "sim-server-1", "PGM", SignalType.Sdi, 0, 0, "Video")
                ]),
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, topoRes.StatusCode);

        // Query edge signals map
        var signals = await client.GetFromJsonAsync<Dictionary<string, SignalEssence?>>("/api/topology/default/signals", JsonOptions);
        Assert.NotNull(signals);
        Assert.Equal("CAM 1 Live", signals!["e-rtr-srv"]?.SignalName);

        // Probe server input 0
        var probe = await client.GetFromJsonAsync<SignalProbeResult>(
            "/api/topology/default/probe?nodeId=sim-server-1&portIndex=0&direction=in&level=Video",
            JsonOptions);
        Assert.NotNull(probe);
        Assert.Equal("CAM 1 Live", probe!.Essence?.SignalName);
        Assert.Equal(SignalPresence.Present, probe.Essence?.Presence);
        Assert.False(probe.IsImpacted);

        // Set LOS via REST -> SignalR event + Audit + degraded probe
        var setRes = await client.PostAsJsonAsync(
            "/api/devices/cam-api-1/signal-state",
            new SetSignalStateRequest(0, SignalPresence.LossOfSignal, SyncLocked: false),
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, setRes.StatusCode);

        var signalREv = await losEventTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(SignalPresence.LossOfSignal, signalREv.Essence.Presence);

        var probeAfterLos = await client.GetFromJsonAsync<SignalProbeResult>(
            "/api/topology/default/probe?nodeId=sim-server-1&portIndex=0&direction=in&level=Video",
            JsonOptions);
        Assert.NotNull(probeAfterLos);
        Assert.Equal(SignalPresence.LossOfSignal, probeAfterLos!.Essence?.Presence);
        Assert.True(probeAfterLos.IsImpacted);

        var audit = await client.GetFromJsonAsync<List<AuditLogEntry>>("/api/audit?action=SIGNAL_STATE_SET", JsonOptions);
        Assert.NotNull(audit);
        Assert.Contains(audit!, a => a.TargetId == "cam-api-1" && a.Succeeded);

        // RBAC check
        await using var authFactory = new AuthEnabledApiFactory();
        await authFactory.InitializeAsync();
        using var authClient = authFactory.CreateClient();

        var adminToken = (await (await authClient.PostAsJsonAsync("/api/auth/login", new LoginRequest("admin", "admin-pass"), JsonOptions))
            .Content.ReadFromJsonAsync<LoginResponse>(JsonOptions))!.Token;
        var viewerToken = (await (await authClient.PostAsJsonAsync("/api/auth/login", new LoginRequest("viewer", "viewer-pass"), JsonOptions))
            .Content.ReadFromJsonAsync<LoginResponse>(JsonOptions))!.Token;
        var opToken = (await (await authClient.PostAsJsonAsync("/api/auth/login", new LoginRequest("op", "op-pass"), JsonOptions))
            .Content.ReadFromJsonAsync<LoginResponse>(JsonOptions))!.Token;

        authClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        await authClient.PostAsJsonAsync(
            "/api/config/devices",
            new DeviceConfigurationRequest("cam-rbac", "RBAC Cam", "SimulatedSignalSource", "simulated", 0, true),
            JsonOptions);

        authClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", viewerToken);
        Assert.Equal(HttpStatusCode.OK, (await authClient.GetAsync("/api/topology/default/signals")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await authClient.GetAsync("/api/topology/default/probe?nodeId=cam-rbac")).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await authClient.PostAsJsonAsync("/api/devices/cam-rbac/signal-state", new SetSignalStateRequest(0, SignalPresence.Bars), JsonOptions)).StatusCode);

        authClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", opToken);
        Assert.Equal(
            HttpStatusCode.OK,
            (await authClient.PostAsJsonAsync("/api/devices/cam-rbac/signal-state", new SetSignalStateRequest(0, SignalPresence.Bars), JsonOptions)).StatusCode);
    }
}
