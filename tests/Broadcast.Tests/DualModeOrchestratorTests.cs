using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Broadcast.Api.Models;
using Broadcast.Api.Services;
using Broadcast.Contracts;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;
using Broadcast.Drivers.Videohub;
using Broadcast.Infrastructure.Catalog;
using Broadcast.Infrastructure.Messaging;
using Broadcast.Infrastructure.Persistence;
using Broadcast.Infrastructure.Profiles;
using Broadcast.Infrastructure.Runtime;
using Broadcast.Infrastructure.Scheduling;
using Broadcast.Infrastructure.Simulators;
using Broadcast.Simulators;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;

namespace Broadcast.Tests;

public sealed class DualModeOrchestratorTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public void SimulatedEndpointAllocator_AssignsUniqueLoopbackIpsWithStandardPorts()
    {
        var vh1 = new DeviceConfiguration("vh-1", "VH 1", "Videohub", "10.0.0.10", 9990, Mode: DeviceOperationMode.Simulated);
        var ep1 = SimulatedEndpointAllocator.ResolveEndpoint(vh1, []);
        Assert.Equal("127.0.10.1", ep1.Host);
        Assert.Equal(9990, ep1.Port);

        var vh1Saved = vh1 with { SimulatedHost = ep1.Host, SimulatedPort = ep1.Port };
        var vh2 = new DeviceConfiguration("vh-2", "VH 2", "Videohub", "10.0.0.11", 9990, Mode: DeviceOperationMode.Simulated);
        var ep2 = SimulatedEndpointAllocator.ResolveEndpoint(vh2, [vh1Saved]);
        Assert.Equal("127.0.10.2", ep2.Host);
        Assert.Equal(9990, ep2.Port);

        var vh2Saved = vh2 with { SimulatedHost = ep2.Host, SimulatedPort = ep2.Port };
        var hd = new DeviceConfiguration("hd-1", "HD 1", "HyperDeck", "", 0, Mode: DeviceOperationMode.Simulated);
        var epHd = SimulatedEndpointAllocator.ResolveEndpoint(hd, [vh1Saved, vh2Saved]);
        Assert.Equal("127.0.10.3", epHd.Host);
        Assert.Equal(9993, epHd.Port);

        // Explicit LAN IP is preserved verbatim.
        var lan = new DeviceConfiguration(
            "vh-lan",
            "VH LAN",
            "Videohub",
            "10.0.0.12",
            9990,
            Mode: DeviceOperationMode.Simulated,
            SimulatedHost: "192.168.50.101",
            SimulatedPort: null);
        var epLan = SimulatedEndpointAllocator.ResolveEndpoint(lan, [vh1Saved, vh2Saved]);
        Assert.Equal("192.168.50.101", epLan.Host);
        Assert.Equal(9990, epLan.Port);
    }

    [Fact]
    public void DriverFactory_ModeSimulated_InstantiatesRealDriverTargetingSimulatedEndpoint()
    {
        var eventBus = new InMemoryEventBus();
        var scheduler = new PollingScheduler(TimeProvider.System);
        var profileLoader = new SnmpProfileLoader();
        var profilesDir = Path.Combine(AppContext.BaseDirectory, "profiles");
        var factory = new DriverFactory(eventBus, scheduler, profileLoader, new DriverFactoryOptions(profilesDir));

        var config = new DeviceConfiguration(
            Id: "vh-dual-1",
            Name: "MCR Videohub",
            DriverType: "Videohub",
            Host: "10.20.1.50",
            Port: 9990,
            Enabled: true,
            Mode: DeviceOperationMode.Simulated,
            SimulatedHost: "127.0.10.5",
            SimulatedPort: 19990);

        var driver = factory.Create(config);
        Assert.IsType<VideohubDriver>(driver);
        Assert.Equal("127.0.10.5:19990", driver.Device.Endpoint);
        Assert.Equal("Videohub", driver.Device.Protocol);
    }

    [Fact]
    public async Task DeviceManagerService_ModeSwitch_ProvisionsAndRemovesDaemonInstance_KeepingId()
    {
        var connectionString = $"Data Source=broadcast_dual_{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        await using var keepAlive = new SqliteConnection(connectionString);
        await keepAlive.OpenAsync();

        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(options => options.UseSqlite(connectionString));
        services.AddScoped<IDeviceConfigurationRepository, SqliteDeviceConfigurationRepository>();
        services.AddScoped<IDeviceRepository, SqliteDeviceRepository>();
        var sp = services.BuildServiceProvider();
        await using (var scope = sp.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureCreatedAsync();
        }

        var eventBus = new InMemoryEventBus();
        var scheduler = new PollingScheduler(TimeProvider.System);
        var profileLoader = new SnmpProfileLoader();
        var profilesDir = Path.Combine(AppContext.BaseDirectory, "profiles");
        var factory = new DriverFactory(eventBus, scheduler, profileLoader, new DriverFactoryOptions(profilesDir));
        var registry = new InMemoryDeviceRegistry();
        var fakeDaemon = new FakeSimulatorDaemonClient();

        using var manager = new DeviceManagerService(
            sp.GetRequiredService<IServiceScopeFactory>(),
            factory,
            registry,
            NullLogger<DeviceManagerService>.Instance,
            fakeDaemon);

        var created = await manager.UpsertAndApplyAsync(new DeviceConfiguration(
            Id: "vh-swap-1",
            Name: "Swap Videohub",
            DriverType: "Videohub",
            Host: "10.20.1.99",
            Port: 9990,
            Enabled: true,
            Mode: DeviceOperationMode.Simulated));

        Assert.Equal("127.0.10.1", created.SimulatedHost);
        Assert.Equal(9990, created.SimulatedPort);
        Assert.Single(fakeDaemon.Provisioned);
        Assert.Equal("vh-swap-1", fakeDaemon.Provisioned[0].Id);
        Assert.Equal("127.0.10.1", fakeDaemon.Provisioned[0].BindAddress);
        Assert.Equal(9990, fakeDaemon.Provisioned[0].Port);

        var simDriver = registry.GetDriver("vh-swap-1");
        Assert.IsType<VideohubDriver>(simDriver);
        Assert.Equal("127.0.10.1:9990", simDriver!.Device.Endpoint);

        // Switch to Real -> removes daemon instance and reconnects real driver to real Host:Port keeping same ID.
        var switched = await manager.SwitchModeAsync("vh-swap-1", DeviceOperationMode.Real);
        Assert.NotNull(switched);
        Assert.Equal(DeviceOperationMode.Real, switched!.Mode);
        Assert.Equal("10.20.1.99", switched.Host);
        Assert.Contains("vh-swap-1", fakeDaemon.RemovedIds);

        var realDriver = registry.GetDriver("vh-swap-1");
        Assert.IsType<VideohubDriver>(realDriver);
        Assert.Equal("10.20.1.99:9990", realDriver!.Device.Endpoint);

        await manager.StopAsync(CancellationToken.None);
        await sp.DisposeAsync();
    }

    [Fact]
    public async Task SqliteMigration_UpgradesLegacyDeviceConfigurationsTable_WithDefaultRealMode()
    {
        var connectionString = $"Data Source=broadcast_legacy_cfg_{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        await using var keepAlive = new SqliteConnection(connectionString);
        await keepAlive.OpenAsync();

        // Seed a legacy DeviceConfigurations table missing Mode/SimulatedHost/SimulatedPort/SimulatorSettingsJson.
        await using (var cmd = keepAlive.CreateCommand())
        {
            cmd.CommandText = """
                CREATE TABLE "devices" (
                    "Id" TEXT NOT NULL CONSTRAINT "PK_devices" PRIMARY KEY,
                    "Name" TEXT NOT NULL,
                    "DeviceType" TEXT NOT NULL,
                    "Protocol" TEXT NOT NULL,
                    "Endpoint" TEXT NOT NULL,
                    "ConnectionState" INTEGER NOT NULL,
                    "ProfileName" TEXT NULL,
                    "MetadataJson" TEXT NULL
                );
                CREATE TABLE "alarms" (
                    "Id" TEXT NOT NULL CONSTRAINT "PK_alarms" PRIMARY KEY,
                    "DeviceId" TEXT NOT NULL,
                    "Code" TEXT NOT NULL,
                    "Severity" INTEGER NOT NULL,
                    "Message" TEXT NOT NULL,
                    "State" INTEGER NOT NULL,
                    "RaisedAt" INTEGER NOT NULL,
                    "AckedAt" INTEGER NULL,
                    "AckedBy" TEXT NULL,
                    "ClearedAt" INTEGER NULL
                );
                CREATE TABLE "DeviceConfigurations" (
                    "Id" TEXT NOT NULL CONSTRAINT "PK_DeviceConfigurations" PRIMARY KEY,
                    "Name" TEXT NOT NULL,
                    "DriverType" TEXT NOT NULL,
                    "Host" TEXT NOT NULL,
                    "Port" INTEGER NOT NULL,
                    "Enabled" INTEGER NOT NULL,
                    "ProfilePath" TEXT NULL,
                    "SettingsJson" TEXT NULL,
                    "BlueprintId" TEXT NULL
                );
                INSERT INTO "DeviceConfigurations" ("Id","Name","DriverType","Host","Port","Enabled")
                VALUES ('legacy-vh-1','Legacy VH','Videohub','10.0.0.50',9990,0);
                """;
            await cmd.ExecuteNonQueryAsync();
        }

        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.RemoveAll<AppDbContext>();
                services.AddDbContext<AppDbContext>(options => options.UseSqlite(connectionString));
            });
        });

        using var client = factory.CreateClient();
        var configs = await client.GetFromJsonAsync<List<DeviceConfiguration>>("/api/config/devices", JsonOptions);
        Assert.NotNull(configs);
        var migrated = Assert.Single(configs!, c => c.Id == "legacy-vh-1");
        Assert.Equal(DeviceOperationMode.Real, migrated.Mode);
        Assert.Null(migrated.SimulatedHost);
        Assert.Null(migrated.SimulatedPort);
        Assert.Null(migrated.SimulatorSettingsJson);
    }

    [Fact]
    public async Task SimulatorBenchEndpoints_EnforceRbac_HandleDaemonOffline_AndAudit()
    {
        // 1. Daemon offline check -> GET returns 200 available:false, POST /faults returns 503.
        var offlineDaemon = new FakeSimulatorDaemonClient { IsOnline = false };
        await using (var offlineFactory = new AuthDaemonApiFactory(offlineDaemon))
        {
            await offlineFactory.InitializeAsync();
            using var client = offlineFactory.CreateClient();
            var opToken = await LoginAsync(client, "op", "op-pass");
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", opToken);

            var status = await client.GetFromJsonAsync<SimulatorDaemonStatus>("/api/simulators", JsonOptions);
            Assert.NotNull(status);
            Assert.False(status!.Available);

            var faultResp = await client.PostAsJsonAsync(
                "/api/simulators/vh-test/faults",
                new SimulatorFaultRequest("vh-test", "force_nak", Enabled: true),
                JsonOptions);
            var faultBody = await faultResp.Content.ReadAsStringAsync();
            Assert.True(faultResp.StatusCode == HttpStatusCode.ServiceUnavailable, $"Expected 503, got {(int)faultResp.StatusCode}: {faultBody}");
        }

        // 2. Daemon online against real SimulatorControlHttpServer -> RBAC + AuditLogs.
        await using var simManager = SimulatorHostManager.CreateEmpty();
        await using var control = new SimulatorControlHttpServer(simManager, port: 0, IPAddress.Loopback);
        await control.StartAsync();

        var httpDaemon = new HttpSimulatorDaemonClient(new SimulatorDaemonOptions
        {
            BaseUrl = $"http://127.0.0.1:{control.Port}",
            TimeoutSeconds = 3
        });

        await using var onlineFactory = new AuthDaemonApiFactory(httpDaemon);
        await onlineFactory.InitializeAsync();
        using var onlineClient = onlineFactory.CreateClient();

        var viewerToken = await LoginAsync(onlineClient, "viewer", "viewer-pass");
        var operatorToken = await LoginAsync(onlineClient, "op", "op-pass");
        var adminToken = await LoginAsync(onlineClient, "admin", "admin-pass");

        // Admin creates a simulated Videohub via API.
        onlineClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var createResp = await onlineClient.PostAsJsonAsync(
            "/api/config/devices",
            new DeviceConfigurationRequest(
                Id: "vh-api-sim",
                Name: "API Sim VH",
                DriverType: "Videohub",
                Host: "10.99.99.10",
                Port: 9990,
                Enabled: true,
                Mode: DeviceOperationMode.Simulated,
                SimulatedHost: "127.0.10.31",
                SimulatedPort: 0),
            JsonOptions);
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);

        // Viewer: GET allowed, mutations forbidden (403).
        onlineClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", viewerToken);
        var simStatus = await onlineClient.GetFromJsonAsync<SimulatorDaemonStatus>("/api/simulators", JsonOptions);
        Assert.NotNull(simStatus);
        Assert.True(simStatus!.Available);
        Assert.Contains(simStatus.Instances, i => i.Id == "vh-api-sim");
        Assert.Equal(HttpStatusCode.OK, (await onlineClient.GetAsync("/api/simulators/vh-api-sim/state")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await onlineClient.GetAsync("/api/simulators/vh-api-sim/wire-log?sinceSeq=0&limit=50")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await onlineClient.PostAsJsonAsync("/api/simulators/vh-api-sim/faults", new { faultType = "force_nak", enabled = true }, JsonOptions)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await onlineClient.PostAsJsonAsync("/api/simulators/vh-api-sim/action", new { action = "front_panel_take", destination = 0, source = 2 }, JsonOptions)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await onlineClient.PostAsJsonAsync("/api/config/devices/vh-api-sim/mode", new SwitchDeviceModeRequest(DeviceOperationMode.Real), JsonOptions)).StatusCode);

        // Operator: fault & action allowed, mode switch forbidden (403).
        onlineClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", operatorToken);
        Assert.Equal(HttpStatusCode.OK, (await onlineClient.PostAsJsonAsync("/api/simulators/vh-api-sim/action", new { action = "front_panel_take", destination = 0, source = 2 }, JsonOptions)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await onlineClient.PostAsJsonAsync("/api/simulators/vh-api-sim/faults", new { faultType = "force_nak", enabled = true }, JsonOptions)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await onlineClient.PostAsJsonAsync("/api/config/devices/vh-api-sim/mode", new SwitchDeviceModeRequest(DeviceOperationMode.Real), JsonOptions)).StatusCode);

        // Admin: mode switch allowed -> 200 OK.
        onlineClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var switchResp = await onlineClient.PostAsJsonAsync("/api/config/devices/vh-api-sim/mode", new SwitchDeviceModeRequest(DeviceOperationMode.Real), JsonOptions);
        Assert.Equal(HttpStatusCode.OK, switchResp.StatusCode);

        var logs = await onlineClient.GetFromJsonAsync<List<AuditLogEntry>>("/api/audit?limit=50", JsonOptions);
        Assert.NotNull(logs);
        Assert.Contains(logs!, l => l.Action == "SIM_ACTION" && l.TargetId == "vh-api-sim");
        Assert.Contains(logs!, l => l.Action == "SIM_FAULT" && l.TargetId == "vh-api-sim");
        Assert.Contains(logs!, l => l.Action == "CONFIG_MODE_SWITCH" && l.TargetId == "vh-api-sim");

        await httpDaemon.DisposeAsync();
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
        public bool IsOnline { get; set; } = true;
        public List<SimulatorProvisionRequest> Provisioned { get; } = [];
        public List<string> RemovedIds { get; } = [];

        public Task<SimulatorDaemonStatus> GetStatusAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(IsOnline
                ? new SimulatorDaemonStatus(true, [], null)
                : new SimulatorDaemonStatus(false, [], "Daemon offline."));

        public Task<SimulatorProvisionResult> EnsureInstanceAsync(SimulatorProvisionRequest request, CancellationToken cancellationToken = default)
        {
            if (!IsOnline) return Task.FromResult(new SimulatorProvisionResult(false, null, "Daemon offline.", DaemonOffline: true));
            Provisioned.Add(request);
            return Task.FromResult(new SimulatorProvisionResult(
                true,
                new SimulatorDaemonInstanceDto(request.Id, request.Protocol, request.BindAddress, request.Port, true, 0, 0, false, false, 0, "ok")));
        }

        public Task<SimulatorOperationResult> RemoveInstanceAsync(string deviceId, CancellationToken cancellationToken = default)
        {
            if (!IsOnline) return Task.FromResult(new SimulatorOperationResult(false, "Daemon offline.", DaemonOffline: true));
            RemovedIds.Add(deviceId);
            return Task.FromResult(new SimulatorOperationResult(true, "Removed"));
        }

        public Task<SimulatorWireLogPage?> GetWireLogAsync(string deviceId, long sinceSeq = 0, int limit = 100, CancellationToken cancellationToken = default) =>
            Task.FromResult<SimulatorWireLogPage?>(IsOnline ? new SimulatorWireLogPage(deviceId, 0, []) : null);

        public Task<SimulatorOperationResult> ClearWireLogAsync(string deviceId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SimulatorOperationResult(IsOnline, IsOnline ? "Cleared" : "Daemon offline.", DaemonOffline: !IsOnline));

        public Task<string?> GetStateJsonAsync(string deviceId, CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(IsOnline ? "{}" : null);

        public Task<SimulatorOperationResult> ExecuteActionAsync(string deviceId, string actionJson, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SimulatorOperationResult(IsOnline, IsOnline ? "OK" : "Daemon offline.", DaemonOffline: !IsOnline));

        public Task<SimulatorOperationResult> ApplyFaultAsync(SimulatorFaultRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SimulatorOperationResult(IsOnline, IsOnline ? "OK" : "Daemon offline.", DaemonOffline: !IsOnline));
    }

    private sealed class AuthDaemonApiFactory(ISimulatorDaemonClient daemonClient) : WebApplicationFactory<Program>, IAsyncLifetime
    {
        private readonly string _connectionString = $"Data Source=broadcast_dual_api_{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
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
}
