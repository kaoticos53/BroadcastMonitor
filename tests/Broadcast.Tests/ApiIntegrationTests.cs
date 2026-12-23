using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Broadcast.Api.Hubs;
using Broadcast.Api.Models;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Core;
using Broadcast.Drivers.Snmp;
using Broadcast.Drivers.Videohub;
using Broadcast.Infrastructure.Persistence;
using Broadcast.Infrastructure.Profiles;
using Broadcast.Tests.Fakes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Broadcast.Tests;

public sealed class BroadcastApiFactory(bool enableSimulation = false) : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string _connectionString = $"Data Source=broadcast_test_{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
    private SqliteConnection? _keepAliveConnection;

    public Task InitializeAsync()
    {
        _keepAliveConnection = new SqliteConnection(_connectionString);
        return _keepAliveConnection.OpenAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("Simulation:Enabled", enableSimulation ? "true" : "false");

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll<AppDbContext>();
            services.AddDbContext<AppDbContext>(options =>
                options.UseSqlite(_connectionString));
        });
    }

    public string ConnectionString => _connectionString;

    async Task IAsyncLifetime.DisposeAsync()
    {
        await DisposeAsync();
        if (_keepAliveConnection is not null)
        {
            await _keepAliveConnection.DisposeAsync();
        }
    }
}

public sealed class ApiIntegrationTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task HealthAndDevicesEndpoints_SupportCrudAndCapabilities()
    {
        await using var factory = new BroadcastApiFactory();
        await factory.InitializeAsync();
        using var client = factory.CreateClient();

        var healthResponse = await client.GetAsync("/api/health");
        Assert.Equal(HttpStatusCode.OK, healthResponse.StatusCode);

        var createRequest = new UpsertDeviceRequest(
            Id: "vh-api-1",
            Name: "API Videohub",
            DeviceType: "VideoRouter",
            Protocol: "Videohub",
            Endpoint: "10.0.0.20:9990",
            Metadata: new Dictionary<string, string> { ["room"] = "MCR" });

        var createResponse = await client.PostAsJsonAsync("/api/devices", createRequest, JsonOptions);
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);

        // Register an active VideohubDriver to expose RouterControl capability.
        var registry = factory.Services.GetRequiredService<IDeviceRegistry>();
        var eventBus = factory.Services.GetRequiredService<IEventBus>();
        await using var transport = new FakeTransport();
        var device = new Device("vh-api-1", "API Videohub", "VideoRouter", "Videohub", "10.0.0.20:9990");
        await using var driver = new VideohubDriver(device, transport, eventBus);
        registry.Register(driver);

        var fetched = await client.GetFromJsonAsync<DeviceSummaryDto>("/api/devices/vh-api-1", JsonOptions);
        Assert.NotNull(fetched);
        Assert.Equal("API Videohub", fetched!.Name);
        Assert.Equal(["TelemetryProvider", "RouterControl", "RouterLockControl", "RouterConfigurationControl"], fetched.Capabilities);

        var all = await client.GetFromJsonAsync<List<DeviceSummaryDto>>("/api/devices", JsonOptions);
        Assert.NotNull(all);
        Assert.Single(all!);

        var deleteResponse = await client.DeleteAsync("/api/devices/vh-api-1");
        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);

        var notFoundResponse = await client.GetAsync("/api/devices/vh-api-1");
        Assert.Equal(HttpStatusCode.NotFound, notFoundResponse.StatusCode);
    }

    [Fact]
    public async Task RouterEndpoints_RouteCrosspoint_HandlesLockConflictAndRejectsNonRouter()
    {
        await using var factory = new BroadcastApiFactory();
        await factory.InitializeAsync();
        using var client = factory.CreateClient();

        var registry = factory.Services.GetRequiredService<IDeviceRegistry>();
        var eventBus = factory.Services.GetRequiredService<IEventBus>();

        await using var vhTransport = new FakeTransport();
        vhTransport.OnSendAsync = (bytes, _) =>
        {
            var text = Encoding.UTF8.GetString(bytes);
            if (text.StartsWith("VIDEO OUTPUT ROUTING:\n0 1\n\n", StringComparison.Ordinal))
            {
                vhTransport.EnqueueIncoming(Encoding.UTF8.GetBytes("VIDEO OUTPUT ROUTING:\n0 1\n\nACK\n\n"));
            }
            return Task.CompletedTask;
        };

        var vhDevice = new Device("vh-rt-1", "Studio Router", "VideoRouter", "Videohub", "127.0.0.1:9990");
        await using var vhDriver = new VideohubDriver(vhDevice, vhTransport, eventBus);
        await vhDriver.StartAsync();
        registry.Register(vhDriver);

        vhTransport.EnqueueIncoming(Encoding.UTF8.GetBytes(
            "VIDEOHUB DEVICE:\nVideo inputs: 2\nVideo outputs: 2\n\n" +
            "VIDEO OUTPUT ROUTING:\n0 0\n1 1\n\n" +
            "VIDEO OUTPUT LOCKS:\n0 U\n1 O\n\n"));

        var deadline = DateTimeOffset.UtcNow.AddSeconds(3);
        while (DateTimeOffset.UtcNow < deadline && (await vhDriver.GetCrosspointsAsync()).Count < 2)
        {
            await Task.Delay(15);
        }

        // Register SNMP driver (non-router).
        var profilePath = Path.Combine(AppContext.BaseDirectory, "profiles", "generic-mib2.json");
        var profile = new SnmpProfileLoader().LoadFromFile(profilePath);
        await using var snmpTransport = new FakeSnmpTransport();
        var snmpDevice = new Device("snmp-rt-1", "SNMP Switch", "GenericSnmp", "SNMP", "127.0.0.1:161", ProfileName: "generic-mib2");
        await using var snmpDriver = new SnmpDeviceDriver(snmpDevice, snmpTransport, profile, eventBus);
        registry.Register(snmpDriver);

        var ports = await client.GetFromJsonAsync<List<RouterPort>>("/api/devices/vh-rt-1/ports", JsonOptions);
        Assert.NotNull(ports);
        Assert.Equal(4, ports!.Count);

        var routeOk = await client.PostAsJsonAsync(
            "/api/devices/vh-rt-1/crosspoints/route",
            new RouteCrosspointRequest(DestinationIndex: 0, SourceIndex: 1, Level: "Video"),
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, routeOk.StatusCode);

        var routed = await routeOk.Content.ReadFromJsonAsync<Crosspoint>(JsonOptions);
        Assert.NotNull(routed);
        Assert.Equal(1, routed!.SourceIndex);

        var routeLocked = await client.PostAsJsonAsync(
            "/api/devices/vh-rt-1/crosspoints/route",
            new RouteCrosspointRequest(DestinationIndex: 1, SourceIndex: 0, Level: "Video"),
            JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, routeLocked.StatusCode);

        var routeNonRouter = await client.PostAsJsonAsync(
            "/api/devices/snmp-rt-1/crosspoints/route",
            new RouteCrosspointRequest(DestinationIndex: 0, SourceIndex: 1, Level: "Video"),
            JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, routeNonRouter.StatusCode);
    }

    [Fact]
    public async Task AlarmsEndpoints_PersistEventBusAlarmsAndSupportAcknowledgeLifecycle()
    {
        await using var factory = new BroadcastApiFactory();
        await factory.InitializeAsync();
        using var client = factory.CreateClient();

        var eventBus = factory.Services.GetRequiredService<IEventBus>();
        var now = DateTimeOffset.UtcNow;
        var alarm = Alarm.Raise("alm-api-1", "srv-1", "TEMP_HIGH", AlarmSeverity.Critical, "CPU temp high", now);

        await eventBus.PublishAsync(new AlarmRaisedEvent("srv-1", alarm, now));

        var activeAlarms = await WaitForAlarmsAsync(client, "/api/alarms?state=Active", expectedCount: 1);
        Assert.Equal("alm-api-1", activeAlarms[0].Id);
        Assert.Equal(AlarmState.Active, activeAlarms[0].State);

        var ackResponse = await client.PostAsJsonAsync(
            "/api/alarms/alm-api-1/acknowledge",
            new AcknowledgeAlarmRequest("operator-1"),
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, ackResponse.StatusCode);

        var acked = await ackResponse.Content.ReadFromJsonAsync<Alarm>(JsonOptions);
        Assert.NotNull(acked);
        Assert.Equal(AlarmState.Acked, acked!.State);
        Assert.Equal("operator-1", acked.AckedBy);

        var duplicateAck = await client.PostAsJsonAsync(
            "/api/alarms/alm-api-1/acknowledge",
            new AcknowledgeAlarmRequest("operator-2"),
            JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, duplicateAck.StatusCode);

        var cleared = acked.Clear(now.AddMinutes(1));
        await eventBus.PublishAsync(new AlarmClearedEvent("srv-1", cleared, cleared.ClearedAt!.Value));

        var clearedAlarms = await WaitForAlarmsAsync(client, "/api/alarms?state=Cleared", expectedCount: 1);
        Assert.Equal(AlarmState.Cleared, clearedAlarms[0].State);
        Assert.Equal("operator-1", clearedAlarms[0].AckedBy);
    }

    [Fact]
    public async Task MonitoringHub_BroadcastsAllDomainEventsFromEventBusInRealTime()
    {
        await using var factory = new BroadcastApiFactory();
        await factory.InitializeAsync();
        using var _ = factory.CreateClient(); // Ensure server & EventBusBridgeService are started.

        var hubUrl = new Uri(factory.Server.BaseAddress, "/hubs/monitoring");
        await using var connection = new HubConnectionBuilder()
            .WithUrl(hubUrl, options =>
            {
                options.Transports = HttpTransportType.LongPolling;
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
            })
            .AddJsonProtocol(options =>
            {
                options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter());
            })
            .Build();

        var paramTcs = new TaskCompletionSource<ParameterChangedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        var alarmRaisedTcs = new TaskCompletionSource<AlarmRaisedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        var alarmClearedTcs = new TaskCompletionSource<AlarmClearedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        var xptTcs = new TaskCompletionSource<CrosspointChangedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stateTcs = new TaskCompletionSource<ConnectionStateChangedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);

        connection.On<ParameterChangedEvent>(MonitoringHubEvents.ParameterChanged, e => paramTcs.TrySetResult(e));
        connection.On<AlarmRaisedEvent>(MonitoringHubEvents.AlarmRaised, e => alarmRaisedTcs.TrySetResult(e));
        connection.On<AlarmClearedEvent>(MonitoringHubEvents.AlarmCleared, e => alarmClearedTcs.TrySetResult(e));
        connection.On<CrosspointChangedEvent>(MonitoringHubEvents.CrosspointChanged, e => xptTcs.TrySetResult(e));
        connection.On<ConnectionStateChangedEvent>(MonitoringHubEvents.ConnectionStateChanged, e => stateTcs.TrySetResult(e));

        await connection.StartAsync();

        var eventBus = factory.Services.GetRequiredService<IEventBus>();
        var now = DateTimeOffset.UtcNow;

        var param = new Parameter("dev-1", "cpu", "CPU Load", 45.2, now, "%");
        var alarm = Alarm.Raise("alm-hub-1", "dev-1", "LINK_DOWN", AlarmSeverity.Warning, "Port down", now);
        var clearedAlarm = alarm.Acknowledge("op").Clear(now.AddSeconds(10));
        var xpt = new Crosspoint("vh-1", 0, 2, "Video", false, now);

        await eventBus.PublishAsync(new ParameterChangedEvent("dev-1", param, now));
        await eventBus.PublishAsync(new AlarmRaisedEvent("dev-1", alarm, now));
        await eventBus.PublishAsync(new AlarmClearedEvent("dev-1", clearedAlarm, now.AddSeconds(10)));
        await eventBus.PublishAsync(new CrosspointChangedEvent("vh-1", xpt, now));
        await eventBus.PublishAsync(new ConnectionStateChangedEvent("dev-1", ConnectionState.Disconnected, ConnectionState.Connected, now));

        var allTasks = Task.WhenAll(
            paramTcs.Task,
            alarmRaisedTcs.Task,
            alarmClearedTcs.Task,
            xptTcs.Task,
            stateTcs.Task);

        await allTasks.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal("cpu", (await paramTcs.Task).Parameter.Id);
        Assert.Equal("alm-hub-1", (await alarmRaisedTcs.Task).Alarm.Id);
        Assert.Equal(AlarmState.Cleared, (await alarmClearedTcs.Task).Alarm.State);
        Assert.Equal(2, (await xptTcs.Task).Crosspoint.SourceIndex);
        Assert.Equal(ConnectionState.Connected, (await stateTcs.Task).CurrentState);
    }

    [Fact]
    public async Task TakeAndAckEndpoints_AndSimulatedDrivers_WorkEndToEnd()
    {
        await using var factory = new BroadcastApiFactory(enableSimulation: true);
        await factory.InitializeAsync();
        using var client = factory.CreateClient();

        // Wait until both simulated devices are registered and connected.
        List<DeviceSummaryDto>? devices = null;
        var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (DateTimeOffset.UtcNow < deadline)
        {
            devices = await client.GetFromJsonAsync<List<DeviceSummaryDto>>("/api/devices", JsonOptions);
            if (devices is not null &&
                devices.Any(d => d.Id == "sim-router-1" && d.ConnectionState == ConnectionState.Connected) &&
                devices.Any(d => d.Id == "sim-server-1" && d.ConnectionState == ConnectionState.Connected))
            {
                break;
            }
            await Task.Delay(25);
        }

        Assert.NotNull(devices);
        var router = devices!.Single(d => d.Id == "sim-router-1");
        var server = devices.Single(d => d.Id == "sim-server-1");
        Assert.Equal(["RouterControl", "RouterLockControl"], router.Capabilities);
        Assert.Equal(["TelemetryProvider", "AlarmSource"], server.Capabilities);

        // POST /api/devices/{id}/take succeeds on unlocked destination.
        var takeOk = await client.PostAsJsonAsync(
            "/api/devices/sim-router-1/take",
            new RouteCrosspointRequest(DestinationIndex: 0, SourceIndex: 3, Level: "Video"),
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, takeOk.StatusCode);
        var routed = await takeOk.Content.ReadFromJsonAsync<Crosspoint>(JsonOptions);
        Assert.NotNull(routed);
        Assert.Equal(3, routed!.SourceIndex);

        // AUX 6 (index 7) starts locked -> 409 Conflict.
        var takeLocked = await client.PostAsJsonAsync(
            "/api/devices/sim-router-1/take",
            new RouteCrosspointRequest(DestinationIndex: 7, SourceIndex: 1, Level: "Video"),
            JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, takeLocked.StatusCode);

        // Simulated telemetry device publishes parameters immediately.
        List<Parameter>? parameters = null;
        deadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (DateTimeOffset.UtcNow < deadline)
        {
            parameters = await client.GetFromJsonAsync<List<Parameter>>("/api/devices/sim-server-1/parameters", JsonOptions);
            if (parameters is { Count: >= 3 })
            {
                break;
            }
            await Task.Delay(25);
        }
        Assert.NotNull(parameters);
        Assert.Contains(parameters!, p => p.Id == "cpu_temp");

        // POST /api/alarms/{id}/ack works on active alarms.
        var eventBus = factory.Services.GetRequiredService<IEventBus>();
        var now = DateTimeOffset.UtcNow;
        var alarm = Alarm.Raise("alm-ack-alias", "sim-server-1", "TEST_ALARM", AlarmSeverity.Warning, "Ack alias test", now);
        await eventBus.PublishAsync(new AlarmRaisedEvent("sim-server-1", alarm, now));
        await WaitForAlarmsAsync(client, "/api/alarms?deviceId=sim-server-1&state=Active", expectedCount: 1);

        var ackResponse = await client.PostAsJsonAsync(
            "/api/alarms/alm-ack-alias/ack",
            new AcknowledgeAlarmRequest("mcr-op"),
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, ackResponse.StatusCode);
        var acked = await ackResponse.Content.ReadFromJsonAsync<Alarm>(JsonOptions);
        Assert.NotNull(acked);
        Assert.Equal(AlarmState.Acked, acked!.State);
        Assert.Equal("mcr-op", acked.AckedBy);
    }

    [Fact]
    public async Task DefaultDevelopmentConfiguration_DoesNotStartLegacyDemoDevices()
    {
        await using var factory = new DefaultSimulationApiFactory();
        await factory.InitializeAsync();
        using var client = factory.CreateClient();

        // Give hosted services a brief moment to initialize if simulation were enabled by mistake.
        await Task.Delay(150);

        var response = await client.GetAsync("/api/devices");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var devices = await response.Content.ReadFromJsonAsync<List<DeviceSummaryDto>>(JsonOptions);
        Assert.NotNull(devices);
        Assert.DoesNotContain(devices!, d => d.Id == "sim-router-1");
        Assert.DoesNotContain(devices!, d => d.Id == "sim-server-1");
        Assert.DoesNotContain(devices!, d => d.Id == "sim-source-1");
    }

    [Fact]
    public async Task DefaultDevelopmentConfiguration_CleansUpRetiredDemoDevices_PreservesManagedOnes()
    {
        var now = DateTimeOffset.UtcNow;

        await using var factory = new DefaultSimulationApiFactory(async db =>
        {
            await db.Database.EnsureCreatedAsync();

            db.Devices.AddRange(
                DeviceEntity.FromDomain(new Device("sim-router-1", "Demo Videohub 8x8", "VideoRouter", "Simulated", "simulated://router-8x8")),
                DeviceEntity.FromDomain(new Device("sim-server-1", "Demo Playout Server", "BroadcastServer", "Simulated", "simulated://playout-01")),
                DeviceEntity.FromDomain(new Device("sim-source-1", "Managed Source", "SignalSource", "Simulated", "simulated://source-1")),
                DeviceEntity.FromDomain(new Device("user-vh-1", "User Videohub", "VideoRouter", "Simulated", "simulated://user-vh-1")));

            db.DeviceConfigurations.AddRange(
                DeviceConfigurationEntity.FromDomain(new DeviceConfiguration("sim-source-1", "Managed Source", "SimulatedSignalSource", "127.0.0.1", 0, Enabled: true)),
                DeviceConfigurationEntity.FromDomain(new DeviceConfiguration("user-vh-1", "User Videohub", "SimulatedRouter", "127.0.0.1", 0, Enabled: true)));

            db.Alarms.AddRange(
                AlarmEntity.FromDomain(Alarm.Raise("alm-sim-srv", "sim-server-1", "TEMP_HIGH", AlarmSeverity.Warning, "Legacy alarm", now)),
                AlarmEntity.FromDomain(Alarm.Raise("alm-user-vh", "user-vh-1", "USER_WARN", AlarmSeverity.Warning, "User alarm", now)));

            db.PortLabels.AddRange(
                new PortLabelEntity
                {
                    Id = "sim-router-1|Output|Video|0",
                    DeviceId = "sim-router-1",
                    Direction = RouterPortDirection.Output,
                    Level = "Video",
                    PortIndex = 0,
                    FixedLabel = "LEGACY OUT",
                    Mode = PortLabelMode.Fixed,
                    UpdatedAt = now
                },
                new PortLabelEntity
                {
                    Id = "sim-source-1|Output|Video|0",
                    DeviceId = "sim-source-1",
                    Direction = RouterPortDirection.Output,
                    Level = "Video",
                    PortIndex = 0,
                    FixedLabel = "CAM MANAGED",
                    Mode = PortLabelMode.Fixed,
                    UpdatedAt = now
                });

            await db.SaveChangesAsync();

            var topologyRepo = new SqliteTopologyRepository(db);
            await topologyRepo.SaveAsync(
                "default",
                new TopologyLayout(
                    Nodes:
                    [
                        new TopologyNodePosition("sim-router-1", 0, 0, TopologyNodeKind.Device),
                        new TopologyNodePosition("sim-server-1", 0, 100, TopologyNodeKind.Device),
                        new TopologyNodePosition("sim-source-1", 0, 200, TopologyNodeKind.Device),
                        new TopologyNodePosition("user-vh-1", 300, 0, TopologyNodeKind.Device)
                    ],
                    Edges:
                    [
                        new TopologyEdge("e-legacy", "sim-router-1", "user-vh-1", "LEGACY", SignalType.Sdi, 0, 0, "Video"),
                        new TopologyEdge("e-managed", "sim-source-1", "user-vh-1", "CAM MANAGED", SignalType.Sdi, 0, 1, "Video")
                    ],
                    UpdatedAt: now,
                    Id: "default",
                    Name: "Default"));
        });

        await factory.InitializeAsync();
        using var client = factory.CreateClient();

        var devices = await client.GetFromJsonAsync<List<DeviceSummaryDto>>("/api/devices", JsonOptions);
        Assert.NotNull(devices);
        Assert.DoesNotContain(devices!, d => d.Id == "sim-router-1");
        Assert.DoesNotContain(devices!, d => d.Id == "sim-server-1");
        Assert.Contains(devices!, d => d.Id == "sim-source-1");
        Assert.Contains(devices!, d => d.Id == "user-vh-1");

        await using var scope = factory.Services.CreateAsyncScope();
        var verifyDb = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var remainingAlarms = await verifyDb.Alarms.AsNoTracking().Select(a => a.Id).ToListAsync();
        Assert.DoesNotContain("alm-sim-srv", remainingAlarms);
        Assert.Contains("alm-user-vh", remainingAlarms);

        var remainingLabels = await verifyDb.PortLabels.AsNoTracking().Select(p => p.DeviceId).ToListAsync();
        Assert.DoesNotContain("sim-router-1", remainingLabels);
        Assert.Contains("sim-source-1", remainingLabels);

        var topologyRepo = new SqliteTopologyRepository(verifyDb);
        var layout = await topologyRepo.GetByIdAsync("default");
        Assert.NotNull(layout);
        Assert.DoesNotContain(layout!.Nodes, n => n.DeviceId == "sim-router-1");
        Assert.DoesNotContain(layout.Nodes, n => n.DeviceId == "sim-server-1");
        Assert.Contains(layout.Nodes, n => n.DeviceId == "sim-source-1");
        Assert.Contains(layout.Nodes, n => n.DeviceId == "user-vh-1");
        Assert.DoesNotContain(layout.Edges, e => e.Id == "e-legacy");
        Assert.Contains(layout.Edges, e => e.Id == "e-managed");
    }

    private sealed class DefaultSimulationApiFactory(Func<AppDbContext, Task>? seedAsync = null)
        : WebApplicationFactory<Program>, IAsyncLifetime
    {
        private readonly string _connectionString = $"Data Source=broadcast_default_sim_{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        private SqliteConnection? _keepAliveConnection;

        public async Task InitializeAsync()
        {
            _keepAliveConnection = new SqliteConnection(_connectionString);
            await _keepAliveConnection.OpenAsync();

            if (seedAsync is not null)
            {
                var options = new DbContextOptionsBuilder<AppDbContext>()
                    .UseSqlite(_connectionString)
                    .Options;
                await using var db = new AppDbContext(options);
                await seedAsync(db);
            }
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");

            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.RemoveAll<AppDbContext>();
                services.AddDbContext<AppDbContext>(options =>
                    options.UseSqlite(_connectionString));
            });
        }

        async Task IAsyncLifetime.DisposeAsync()
        {
            await DisposeAsync();
            if (_keepAliveConnection is not null)
            {
                await _keepAliveConnection.DisposeAsync();
            }
        }
    }

    private static async Task<List<Alarm>> WaitForAlarmsAsync(HttpClient client, string url, int expectedCount)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(3);
        while (DateTimeOffset.UtcNow < deadline)
        {
            var alarms = await client.GetFromJsonAsync<List<Alarm>>(url, JsonOptions);
            if (alarms is not null && alarms.Count >= expectedCount)
            {
                return alarms;
            }

            await Task.Delay(20);
        }

        throw new TimeoutException($"Timed out waiting for {expectedCount} alarm(s) from {url}.");
    }
}
