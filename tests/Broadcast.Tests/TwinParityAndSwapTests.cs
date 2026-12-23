using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Serialization;
using Broadcast.Api.Models;
using Broadcast.Contracts;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;
using Broadcast.Infrastructure.Catalog;
using Broadcast.Infrastructure.Persistence;
using Broadcast.Infrastructure.Runtime;
using Broadcast.Infrastructure.Simulators;
using Broadcast.Simulators;
using Broadcast.Simulators.Profiles;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Broadcast.Tests;

public sealed class TwinParityAndSwapTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task CatalogBlueprints_AllProtocolDevices_DefineValidSimulatorDefaults()
    {
        var repoRoot = FindRepoRoot();
        var catalogDir = Path.Combine(repoRoot, "catalog");
        Assert.True(Directory.Exists(catalogDir), $"Catalog directory not found: {catalogDir}");

        var files = Directory.EnumerateFiles(catalogDir, "*.json", SearchOption.TopDirectoryOnly)
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        Assert.NotEmpty(files);

        foreach (var file in files)
        {
            var bytes = await File.ReadAllBytesAsync(file);
            var hasUtf8Bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
            Assert.False(hasUtf8Bom, $"Catalog file '{Path.GetFileName(file)}' must be UTF-8 without BOM.");
        }

        var loader = new JsonDeviceCatalogLoader(new DeviceCatalogOptions(catalogDir));
        var blueprints = await loader.GetAllAsync();
        Assert.NotEmpty(blueprints);

        var protocolCount = 0;

        foreach (var blueprint in blueprints)
        {
            if (!SimulatedEndpointAllocator.SupportsProtocolSimulation(blueprint.DriverType))
            {
                continue;
            }

            protocolCount++;
            Assert.NotNull(blueprint.SimulatorDefaults);
            Assert.True(
                blueprint.SimulatorDefaults!.SupportsSimulation,
                $"Blueprint '{blueprint.Id}' must declare simulatorDefaults.supportsSimulation=true.");
            Assert.InRange(blueprint.SimulatorDefaults.DefaultSimulatedPort, 1, 65535);

            var cfg = new DeviceConfiguration(
                Id: blueprint.Id,
                Name: blueprint.Name,
                DriverType: blueprint.DriverType,
                Host: "10.0.0.10",
                Port: blueprint.DefaultPort,
                Enabled: true,
                ProfilePath: blueprint.SnmpProfilePath,
                Mode: DeviceOperationMode.Simulated);

            if (!string.IsNullOrWhiteSpace(blueprint.SimulatorDefaults.DefaultSimulatorSettingsJson))
            {
                var resolvedOptions = SimulatedEndpointAllocator.BuildSimulatorOptionsJson(cfg, blueprint);
                Assert.Equal(
                    blueprint.SimulatorDefaults.DefaultSimulatorSettingsJson.Trim(),
                    resolvedOptions);
            }
        }

        Assert.True(protocolCount >= 16, $"Expected at least 16 protocol-backed blueprints, found {protocolCount}.");
    }

    [Fact]
    public async Task SwitchPlantMode_DryRunPreviewsChanges_LiveRunSwitchesOnlyCompatibleDevices_AndAudits()
    {
        var fakeDaemon = new FakeSimulatorDaemonClient();
        await using var factory = new AuthPlantApiFactory(fakeDaemon);
        await factory.InitializeAsync();
        using var client = factory.CreateClient();

        var viewerToken = await LoginAsync(client, "viewer", "viewer-pass");
        var operatorToken = await LoginAsync(client, "op", "op-pass");
        var adminToken = await LoginAsync(client, "admin", "admin-pass");

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        // Seed 1 compatible Real device, 1 compatible Simulated device without Real Host, and 1 diagram utility.
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync(
            "/api/config/devices",
            new DeviceConfigurationRequest(
                Id: "vh-plant-1",
                Name: "Plant Videohub",
                DriverType: "Videohub",
                Host: "10.10.1.10",
                Port: 9990,
                Enabled: true,
                Mode: DeviceOperationMode.Real),
            JsonOptions)).StatusCode);

        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync(
            "/api/config/devices",
            new DeviceConfigurationRequest(
                Id: "hd-plant-1",
                Name: "Plant HyperDeck",
                DriverType: "HyperDeck",
                Host: "",
                Port: 9993,
                Enabled: true,
                Mode: DeviceOperationMode.Simulated,
                SimulatedHost: "127.0.10.50",
                SimulatedPort: 9993),
            JsonOptions)).StatusCode);

        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync(
            "/api/config/devices",
            new DeviceConfigurationRequest(
                Id: "src-plant-1",
                Name: "Plant Signal Source",
                DriverType: "SimulatedSignalSource",
                Host: "simulated",
                Port: 0,
                Enabled: true),
            JsonOptions)).StatusCode);

        // RBAC: Viewer and Operator receive 403.
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", viewerToken);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(
            "/api/config/devices/switch-mode",
            new SwitchPlantModeRequest(DeviceOperationMode.Simulated, DryRun: true),
            JsonOptions)).StatusCode);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", operatorToken);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(
            "/api/config/devices/switch-mode",
            new SwitchPlantModeRequest(DeviceOperationMode.Simulated, DryRun: true),
            JsonOptions)).StatusCode);

        // Admin dry-run -> previews changes, mutates nothing, writes no audit log.
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var dryResp = await client.PostAsJsonAsync(
            "/api/config/devices/switch-mode",
            new SwitchPlantModeRequest(DeviceOperationMode.Simulated, DryRun: true),
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, dryResp.StatusCode);
        var dryResult = await dryResp.Content.ReadFromJsonAsync<SwitchPlantModeResultDto>(JsonOptions);
        Assert.NotNull(dryResult);
        Assert.True(dryResult!.DryRun);
        Assert.Equal(DeviceOperationMode.Simulated, dryResult.TargetMode);

        var vhPreview = Assert.Single(dryResult.Items, i => i.DeviceId == "vh-plant-1");
        Assert.Equal(DeviceOperationMode.Real, vhPreview.PreviousMode);
        Assert.Equal(DeviceOperationMode.Simulated, vhPreview.NextMode);
        Assert.False(vhPreview.Applied);
        Assert.Null(vhPreview.SkippedReason);
        Assert.NotNull(vhPreview.TargetEndpoint);

        var srcPreview = Assert.Single(dryResult.Items, i => i.DeviceId == "src-plant-1");
        Assert.False(srcPreview.Applied);
        Assert.False(string.IsNullOrWhiteSpace(srcPreview.SkippedReason));

        var configsAfterDry = await client.GetFromJsonAsync<List<DeviceConfiguration>>("/api/config/devices", JsonOptions);
        Assert.Equal(DeviceOperationMode.Real, Assert.Single(configsAfterDry!, c => c.Id == "vh-plant-1").Mode);

        var auditAfterDry = await client.GetFromJsonAsync<List<AuditLogEntry>>("/api/audit?limit=50", JsonOptions);
        Assert.DoesNotContain(auditAfterDry!, l => l.Action == "PLANT_MODE_SWITCH");

        // Admin live run -> Simulated.
        var liveSimResp = await client.PostAsJsonAsync(
            "/api/config/devices/switch-mode",
            new SwitchPlantModeRequest(DeviceOperationMode.Simulated, DryRun: false),
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, liveSimResp.StatusCode);
        var liveSim = await liveSimResp.Content.ReadFromJsonAsync<SwitchPlantModeResultDto>(JsonOptions);
        Assert.NotNull(liveSim);
        Assert.False(liveSim!.DryRun);
        Assert.True(Assert.Single(liveSim.Items, i => i.DeviceId == "vh-plant-1").Applied);
        Assert.False(Assert.Single(liveSim.Items, i => i.DeviceId == "src-plant-1").Applied);

        var auditAfterLive = await client.GetFromJsonAsync<List<AuditLogEntry>>("/api/audit?limit=50", JsonOptions);
        Assert.Contains(auditAfterLive!, l => l.Action == "PLANT_MODE_SWITCH");

        // Admin live run -> Real (hd-plant-1 has empty Real Host so it is skipped without failing batch).
        var liveRealResp = await client.PostAsJsonAsync(
            "/api/config/devices/switch-mode",
            new SwitchPlantModeRequest(DeviceOperationMode.Real, DryRun: false),
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, liveRealResp.StatusCode);
        var liveReal = await liveRealResp.Content.ReadFromJsonAsync<SwitchPlantModeResultDto>(JsonOptions);
        Assert.NotNull(liveReal);
        Assert.True(Assert.Single(liveReal!.Items, i => i.DeviceId == "vh-plant-1").Applied);

        var hdRealItem = Assert.Single(liveReal.Items, i => i.DeviceId == "hd-plant-1");
        Assert.False(hdRealItem.Applied);
        Assert.Contains("Host", hdRealItem.SkippedReason ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SwapSimulatedToReal_PreservesTopologyLabelsSalvosSnapshotsAndRules()
    {
        var simPort = AllocateFreeTcpPort();
        await using var simManager = SimulatorHostManager.CreateEmpty();
        await using var control = new SimulatorControlHttpServer(simManager, port: 0, IPAddress.Loopback);
        await control.StartAsync();

        // Standalone VideohubTcpSimulator acting as real hardware #2.
        await using var realHardwareSim = new VideohubTcpSimulator(
            new VideohubProfileOptions
            {
                ModelName = "Real Hardware Videohub 12x12",
                VideoInputs = 12,
                VideoOutputs = 12,
                SerialPorts = 1
            },
            port: 0,
            bindAddress: IPAddress.Loopback);
        await realHardwareSim.StartListeningAsync();
        var realPort = realHardwareSim.Port;

        await using var httpDaemon = new HttpSimulatorDaemonClient(new SimulatorDaemonOptions
        {
            BaseUrl = $"http://127.0.0.1:{control.Port}",
            TimeoutSeconds = 5
        });

        await using var factory = new OpenDaemonApiFactory(httpDaemon);
        await factory.InitializeAsync();
        using var client = factory.CreateClient();

        // 1. Create Videohub in Simulated mode pointing Real Host/Port at realHardwareSim.
        var createResp = await client.PostAsJsonAsync(
            "/api/config/devices",
            new DeviceConfigurationRequest(
                Id: "vh-swap-e2e",
                Name: "Swap E2E Videohub",
                DriverType: "Videohub",
                Host: "127.0.0.1",
                Port: realPort,
                Enabled: true,
                BlueprintId: "bmd-smart-videohub-cleanswitch-12x12",
                Mode: DeviceOperationMode.Simulated,
                SimulatedHost: "127.0.0.1",
                SimulatedPort: simPort),
            JsonOptions);
        var createBody = await createResp.Content.ReadAsStringAsync();
        Assert.True(createResp.StatusCode == HttpStatusCode.Created, $"Create failed: {(int)createResp.StatusCode} {createBody}");

        await WaitForDeviceConnectedAsync(client, "vh-swap-e2e", $"127.0.0.1:{simPort}");

        // 2. Wire topology, port label, salvo, snapshot, and automation rule referencing vh-swap-e2e.
        var topoResp = await client.PutAsJsonAsync(
            "/api/topologies/main",
            new SaveTopologyRequest(
                Nodes:
                [
                    new TopologyNodePosition("vh-swap-e2e", 120, 80),
                    new TopologyNodePosition("ext-mon-1", 460, 80, TopologyNodeKind.VirtualDestination, "PGM Mon")
                ],
                Edges:
                [
                    new TopologyEdge("edge-swap-1", "vh-swap-e2e", "ext-mon-1", "SDI OUT 2", SignalType.Sdi, 1, 0, "Video")
                ],
                Name: "Main Plant"),
            JsonOptions);
        topoResp.EnsureSuccessStatusCode();

        var labelResp = await client.PutAsJsonAsync(
            "/api/devices/vh-swap-e2e/port-labels",
            new UpsertPortLabelConfigRequest(RouterPortDirection.Input, 0, "CAM A", PortLabelMode.Fixed, "Video", false),
            JsonOptions);
        labelResp.EnsureSuccessStatusCode();

        var salvoResp = await client.PostAsJsonAsync(
            "/api/salvos",
            new UpsertSalvoRequest(
                Id: "salvo-swap-1",
                Name: "Route In3 to Out1",
                Entries: [new SalvoEntry("vh-swap-e2e", DestinationIndex: 1, SourceIndex: 3, Level: "Video")],
                Description: "E2E swap verification"),
            JsonOptions);
        salvoResp.EnsureSuccessStatusCode();

        var snapResp = await client.PostAsJsonAsync(
            "/api/devices/vh-swap-e2e/snapshots",
            new CaptureRouterSnapshotRequest("Pre-Swap", "Captured in Simulated mode"),
            JsonOptions);
        snapResp.EnsureSuccessStatusCode();

        var ruleResp = await client.PostAsJsonAsync(
            "/api/automation/rules",
            new UpsertAutomationRuleRequest(
                Id: "rule-swap-1",
                Name: "Swap Failover Rule",
                Enabled: true,
                SourceDeviceId: "vh-swap-e2e",
                TriggerKind: AutomationTriggerKind.ConnectionLost,
                AlarmCode: null,
                ParameterId: null,
                ComparisonOperator: null,
                ThresholdValue: null,
                PortIndex: null,
                HoldOffSeconds: 5,
                CooldownSeconds: 10,
                Actions:
                [
                    new AutomationActionSpec(
                        AutomationActionKind.RouteCrosspoint,
                        TargetDeviceId: "vh-swap-e2e",
                        DestinationIndex: 0,
                        SourceIndex: 2,
                        Level: "Video")
                ]),
            JsonOptions);
        ruleResp.EnsureSuccessStatusCode();

        // 3. Execute salvo while in Simulated mode and verify real hardware #2 is untouched.
        var simExecResp = await client.PostAsync("/api/salvos/salvo-swap-1/execute", content: null);
        simExecResp.EnsureSuccessStatusCode();
        var simExec = await simExecResp.Content.ReadFromJsonAsync<SalvoExecutionResult>(JsonOptions);
        Assert.NotNull(simExec);
        Assert.True(simExec!.AllSucceeded);
        Assert.NotEqual(3, realHardwareSim.GetRoutingSnapshot().GetValueOrDefault(1, -1));

        // 4. Swap in-place to Real mode (connects same VideohubDriver to realHardwareSim #2).
        var swapResp = await client.PostAsJsonAsync(
            "/api/config/devices/vh-swap-e2e/mode",
            new SwitchDeviceModeRequest(DeviceOperationMode.Real),
            JsonOptions);
        swapResp.EnsureSuccessStatusCode();

        await WaitForDeviceConnectedAsync(client, "vh-swap-e2e", $"127.0.0.1:{realPort}");

        // 5. Verify 100% preservation of all plant artifacts & live routing on real hardware #2.
        var topo = await client.GetFromJsonAsync<TopologyLayout>("/api/topologies/main", JsonOptions);
        Assert.NotNull(topo);
        Assert.Contains(topo!.Nodes, n => n.DeviceId == "vh-swap-e2e");
        Assert.Contains(topo.Edges, e => e.SourceDeviceId == "vh-swap-e2e");

        var labels = await client.GetFromJsonAsync<List<PortLabelConfig>>("/api/devices/vh-swap-e2e/port-labels", JsonOptions);
        Assert.Contains(labels!, l => l.Direction == RouterPortDirection.Input && l.PortIndex == 0 && l.FixedLabel == "CAM A");

        var salvos = await client.GetFromJsonAsync<List<RoutingSalvo>>("/api/salvos", JsonOptions);
        Assert.Contains(salvos!, s => s.Id == "salvo-swap-1");

        var snapshots = await client.GetFromJsonAsync<List<RouterSnapshot>>("/api/devices/vh-swap-e2e/snapshots", JsonOptions);
        Assert.Contains(snapshots!, s => s.Name == "Pre-Swap");

        var rules = await client.GetFromJsonAsync<List<AutomationRule>>("/api/automation/rules", JsonOptions);
        Assert.Contains(rules!, r => r.Id == "rule-swap-1" && r.SourceDeviceId == "vh-swap-e2e");

        var realExecResp = await client.PostAsync("/api/salvos/salvo-swap-1/execute", content: null);
        realExecResp.EnsureSuccessStatusCode();
        var realExec = await realExecResp.Content.ReadFromJsonAsync<SalvoExecutionResult>(JsonOptions);
        Assert.NotNull(realExec);
        Assert.True(realExec!.AllSucceeded);

        // Confirm routing landed on realHardwareSim #2.
        var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (realHardwareSim.GetRoutingSnapshot().GetValueOrDefault(1, -1) == 3)
            {
                break;
            }
            await Task.Delay(50);
        }
        Assert.Equal(3, realHardwareSim.GetRoutingSnapshot().GetValueOrDefault(1, -1));
    }

    [Fact]
    public async Task ConnectedDriver_ClearsStalePersistedConnectionLostAlarm_AndResolvesIncomingSignal()
    {
        var simPort = AllocateFreeTcpPort();
        await using var simManager = SimulatorHostManager.CreateEmpty();
        await using var control = new SimulatorControlHttpServer(simManager, port: 0, IPAddress.Loopback);
        await control.StartAsync();

        await using var httpDaemon = new HttpSimulatorDaemonClient(new SimulatorDaemonOptions
        {
            BaseUrl = $"http://127.0.0.1:{control.Port}",
            TimeoutSeconds = 5
        });

        await using var factory = new OpenDaemonApiFactory(httpDaemon);
        await factory.InitializeAsync();

        // Force host creation so DB schema exists, then seed stale Active CONNECTION_LOST alarm.
        using var client = factory.CreateClient();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var alarmRepo = scope.ServiceProvider.GetRequiredService<IAlarmRepository>();
            var staleAlarm = Alarm.Raise(
                id: "vh-stale-1:connection_lost",
                deviceId: "vh-stale-1",
                code: "CONNECTION_LOST",
                severity: AlarmSeverity.Critical,
                message: "Stale alarm from previous run",
                raisedAt: DateTimeOffset.UtcNow.AddMinutes(-5));
            await alarmRepo.UpsertAsync(staleAlarm);
        }

        // Seed signal source and simulated Videohub + topology edge.
        var srcResp = await client.PostAsJsonAsync(
            "/api/config/devices",
            new DeviceConfigurationRequest(
                Id: "cam-stale-1",
                Name: "CAM STALE 1",
                DriverType: "SimulatedSignalSource",
                Host: "simulated",
                Port: 0,
                Enabled: true,
                SettingsJson: "{\"signalName\":\"CAM STALE 1\",\"videoFormat\":\"1080p50\",\"mediaLabel\":\"3G-SDI\",\"portCount\":\"1\"}",
                BlueprintId: "virtual-signal-source"),
            JsonOptions);
        srcResp.EnsureSuccessStatusCode();

        var topoResp = await client.PutAsJsonAsync(
            "/api/topologies/default",
            new SaveTopologyRequest(
                Nodes:
                [
                    new TopologyNodePosition("cam-stale-1", 40, 40),
                    new TopologyNodePosition("vh-stale-1", 380, 40)
                ],
                Edges:
                [
                    new TopologyEdge("e-stale-1", "cam-stale-1", "vh-stale-1", null, SignalType.Sdi, 0, 0, "Video")
                ],
                Name: "Default"),
            JsonOptions);
        topoResp.EnsureSuccessStatusCode();

        var vhResp = await client.PostAsJsonAsync(
            "/api/config/devices",
            new DeviceConfigurationRequest(
                Id: "vh-stale-1",
                Name: "Stale Alarm Videohub",
                DriverType: "Videohub",
                Host: "127.0.0.1",
                Port: 9990,
                Enabled: true,
                BlueprintId: "bmd-videohub-mini-8x4-12g",
                Mode: DeviceOperationMode.Simulated,
                SimulatedHost: "127.0.0.1",
                SimulatedPort: simPort),
            JsonOptions);
        vhResp.EnsureSuccessStatusCode();

        await WaitForDeviceConnectedAsync(client, "vh-stale-1", $"127.0.0.1:{simPort}");

        // Stale Active CONNECTION_LOST alarm must be cleared automatically once connected.
        var activeAlarms = new List<Alarm>();
        var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (DateTimeOffset.UtcNow < deadline)
        {
            activeAlarms = await client.GetFromJsonAsync<List<Alarm>>(
                "/api/alarms?deviceId=vh-stale-1&state=Active",
                JsonOptions) ?? [];
            if (activeAlarms.Count == 0)
            {
                break;
            }
            await Task.Delay(100);
        }
        Assert.Empty(activeAlarms);

        // Live state must trace CAM STALE 1 on vh-stale-1 Input 0 with IsLostOrImpacted == false.
        var live = await client.GetFromJsonAsync<TopologyLiveStateDto>(
            "/api/topology/live-state?topologyId=default",
            JsonOptions);
        Assert.NotNull(live);
        Assert.NotNull(live!.ResolvedPortLabelsByDevice);
        var vhLabels = live.ResolvedPortLabelsByDevice!["vh-stale-1"];
        var in0 = Assert.Single(vhLabels, l => l.Direction == RouterPortDirection.Input && l.PortIndex == 0 && l.Level == "Video");
        Assert.False(in0.IsLostOrImpacted);
        Assert.Equal("CAM STALE 1", in0.TracedSourceLabel);
    }

    private static async Task WaitForDeviceConnectedAsync(HttpClient client, string deviceId, string expectedEndpoint)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(8);
        DeviceSummaryDto? last = null;
        while (DateTimeOffset.UtcNow < deadline)
        {
            var devices = await client.GetFromJsonAsync<List<DeviceSummaryDto>>("/api/devices", JsonOptions);
            last = devices?.FirstOrDefault(d => d.Id == deviceId);
            if (last is not null &&
                last.ConnectionState == ConnectionState.Connected &&
                string.Equals(last.Endpoint, expectedEndpoint, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            await Task.Delay(100);
        }

        Assert.Fail(
            $"Device '{deviceId}' did not reach Connected at '{expectedEndpoint}'. " +
            $"Last state: {last?.ConnectionState} endpoint={last?.Endpoint}");
    }

    private static int AllocateFreeTcpPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "BroadcastMonitor.sln")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate repository root containing BroadcastMonitor.sln.");
    }

    private static async Task<string> LoginAsync(HttpClient client, string username, string password)
    {
        var resp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(username, password), JsonOptions);
        resp.EnsureSuccessStatusCode();
        var body = await resp.Content.ReadFromJsonAsync<LoginResponse>(JsonOptions);
        return body!.Token;
    }

    private sealed class FakeSimulatorDaemonClient : ISimulatorDaemonClient
    {
        public Task<SimulatorDaemonStatus> GetStatusAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new SimulatorDaemonStatus(true, [], null));

        public Task<SimulatorProvisionResult> EnsureInstanceAsync(SimulatorProvisionRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SimulatorProvisionResult(
                true,
                new SimulatorDaemonInstanceDto(request.Id, request.Protocol, request.BindAddress, request.Port, true, 0, 0, false, false, 0, "ok")));

        public Task<SimulatorOperationResult> RemoveInstanceAsync(string deviceId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SimulatorOperationResult(true, "Removed"));

        public Task<SimulatorWireLogPage?> GetWireLogAsync(string deviceId, long sinceSeq = 0, int limit = 100, CancellationToken cancellationToken = default) =>
            Task.FromResult<SimulatorWireLogPage?>(new SimulatorWireLogPage(deviceId, 0, []));

        public Task<SimulatorOperationResult> ClearWireLogAsync(string deviceId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SimulatorOperationResult(true, "Cleared"));

        public Task<string?> GetStateJsonAsync(string deviceId, CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>("{}");

        public Task<SimulatorOperationResult> ExecuteActionAsync(string deviceId, string actionJson, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SimulatorOperationResult(true, "OK"));

        public Task<SimulatorOperationResult> ApplyFaultAsync(SimulatorFaultRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SimulatorOperationResult(true, "OK"));
    }

    private sealed class AuthPlantApiFactory(ISimulatorDaemonClient daemonClient) : WebApplicationFactory<Program>, IAsyncLifetime
    {
        private readonly string _connectionString = $"Data Source=broadcast_twin5_auth_{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        private SqliteConnection? _keepAlive;

        public Task InitializeAsync()
        {
            _keepAlive = new SqliteConnection(_connectionString);
            return _keepAlive.OpenAsync();
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("Simulation:Enabled", "false");
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Auth:Enabled"] = "true",
                    ["Auth:SigningKey"] = "unit-test-signing-key-must-be-at-least-32-chars!",
                    ["Auth:TokenLifetimeMinutes"] = "60",
                    ["Auth:Users:0:Username"] = "viewer",
                    ["Auth:Users:0:Password"] = "viewer-pass",
                    ["Auth:Users:0:Role"] = "Viewer",
                    ["Auth:Users:1:Username"] = "op",
                    ["Auth:Users:1:Password"] = "op-pass",
                    ["Auth:Users:1:Role"] = "Operator",
                    ["Auth:Users:2:Username"] = "admin",
                    ["Auth:Users:2:Password"] = "admin-pass",
                    ["Auth:Users:2:Role"] = "Admin"
                });
            });

            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.RemoveAll<AppDbContext>();
                services.AddDbContext<AppDbContext>(options => options.UseSqlite(_connectionString));
                services.RemoveAll<ISimulatorDaemonClient>();
                services.AddSingleton(daemonClient);
            });
        }

        async Task IAsyncLifetime.DisposeAsync()
        {
            await DisposeAsync();
            if (_keepAlive is not null) await _keepAlive.DisposeAsync();
        }
    }

    private sealed class OpenDaemonApiFactory(ISimulatorDaemonClient daemonClient) : WebApplicationFactory<Program>, IAsyncLifetime
    {
        private readonly string _connectionString = $"Data Source=broadcast_twin5_e2e_{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        private SqliteConnection? _keepAlive;

        public Task InitializeAsync()
        {
            _keepAlive = new SqliteConnection(_connectionString);
            return _keepAlive.OpenAsync();
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("Simulation:Enabled", "false");
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Auth:Enabled"] = "false"
                });
            });

            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.RemoveAll<AppDbContext>();
                services.AddDbContext<AppDbContext>(options => options.UseSqlite(_connectionString));
                services.RemoveAll<ISimulatorDaemonClient>();
                services.AddSingleton(daemonClient);
            });
        }

        async Task IAsyncLifetime.DisposeAsync()
        {
            await DisposeAsync();
            if (_keepAlive is not null) await _keepAlive.DisposeAsync();
        }
    }
}
