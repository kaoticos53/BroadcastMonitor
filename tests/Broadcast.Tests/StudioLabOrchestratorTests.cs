using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Broadcast.Api.Models;
using Broadcast.Contracts;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;
using Broadcast.Infrastructure.Lab;
using Broadcast.Infrastructure.Messaging;
using Broadcast.Infrastructure.Persistence;
using Broadcast.Infrastructure.Runtime;
using Broadcast.Simulators;
using Broadcast.Simulators.Profiles;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Broadcast.Tests;

public sealed class StudioLabOrchestratorTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private sealed class FakeHttpRestTransport : IHttpRestTransport
    {
        public string? LastPostPath { get; private set; }
        public string? LastPostBody { get; private set; }
        public bool ShouldThrow { get; set; }

        public Uri BaseUri { get; } = new("http://127.0.0.1:8099");
        public ConnectionState State => ConnectionState.Connected;
#pragma warning disable CS0067
        public event EventHandler<ConnectionState>? StateChanged;
#pragma warning restore CS0067

        public Task ConnectAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DisconnectAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public ValueTask SendAsync(ReadOnlyMemory<byte> payload, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => ValueTask.FromResult(0);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        public Task<HttpRestResponse> GetAsync(
            string requestUri,
            IReadOnlyDictionary<string, string>? headers = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new HttpRestResponse(200, "[]"));

        public Task<HttpRestResponse> PatchAsync(
            string requestUri,
            string content,
            string mediaType = "application/json",
            IReadOnlyDictionary<string, string>? headers = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new HttpRestResponse(200, "{}"));

        public Task<HttpRestResponse> SendAsync(
            string method,
            string requestUri,
            string? content = null,
            string mediaType = "application/json",
            IReadOnlyDictionary<string, string>? headers = null,
            CancellationToken cancellationToken = default)
        {
            if (ShouldThrow)
            {
                throw new HttpRequestException("Simulator control server unreachable.");
            }

            LastPostPath = requestUri;
            LastPostBody = content;
            return Task.FromResult(new HttpRestResponse(200, """{"ok":true,"message":"Applied"}"""));
        }
    }

    private sealed class ProductionApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
    {
        private readonly string _connectionString = $"Data Source=broadcast_prod_lab_{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        private SqliteConnection? _keepAlive;

        public Task InitializeAsync()
        {
            _keepAlive = new SqliteConnection(_connectionString);
            return _keepAlive.OpenAsync();
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Production");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.RemoveAll<AppDbContext>();
                services.AddDbContext<AppDbContext>(options => options.UseSqlite(_connectionString));
            });
        }

        async Task IAsyncLifetime.DisposeAsync()
        {
            await DisposeAsync();
            if (_keepAlive is not null) await _keepAlive.DisposeAsync();
        }
    }

    [Fact]
    public async Task SimulatorControlHttpServer_StatusAndFaultInjection_WorkOnEphemeralPort()
    {
        var scenario = new SimulatorScenario(
            Id: "ctrl-test",
            Name: "Control Test Scenario",
            Devices:
            [
                new ResolvedScenarioDevice(
                    Id: "vh-ctrl-1",
                    Port: 0,
                    Profile: new SimulatorProfile(
                        Id: "test-vh",
                        Name: "Test VH",
                        Protocol: SimulatorProtocol.Videohub,
                        Port: 0,
                        Videohub: new VideohubProfileOptions { VideoInputs = 4, VideoOutputs = 4 }))
            ]);

        await using var manager = SimulatorHostManager.FromScenario(scenario, IPAddress.Loopback);
        await manager.StartAllAsync();

        await using var controlServer = new SimulatorControlHttpServer(manager, port: 0, IPAddress.Loopback);
        await controlServer.StartAsync();

        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{controlServer.Port}") };

        // Status
        var status = await http.GetFromJsonAsync<List<JsonElement>>("/control/status");
        Assert.NotNull(status);
        Assert.Single(status!);
        Assert.Equal("vh-ctrl-1", status[0].GetProperty("id").GetString());
        Assert.True(status[0].GetProperty("isListening").GetBoolean());
        Assert.Equal(0, status[0].GetProperty("extraLatencyMs").GetInt32());

        // Inject latency
        var latRes = await http.PostAsJsonAsync("/control/faults", new { deviceId = "vh-ctrl-1", faultType = "latency", latencyMs = 350 });
        Assert.Equal(HttpStatusCode.OK, latRes.StatusCode);
        Assert.Equal(350, manager.Instances[0].ExtraLatencyMs);

        // Clear
        var clearRes = await http.PostAsJsonAsync("/control/faults", new { deviceId = "vh-ctrl-1", faultType = "clear" });
        Assert.Equal(HttpStatusCode.OK, clearRes.StatusCode);
        Assert.Equal(0, manager.Instances[0].ExtraLatencyMs);

        // Drop & Resume
        var dropRes = await http.PostAsJsonAsync("/control/faults", new { deviceId = "vh-ctrl-1", faultType = "drop_connection" });
        Assert.Equal(HttpStatusCode.OK, dropRes.StatusCode);
        Assert.False(manager.Instances[0].IsListening);

        var resumeRes = await http.PostAsJsonAsync("/control/faults", new { deviceId = "vh-ctrl-1", faultType = "resume" });
        Assert.Equal(HttpStatusCode.OK, resumeRes.StatusCode);
        Assert.True(manager.Instances[0].IsListening);

        // Unknown device -> 404
        var unknownRes = await http.PostAsJsonAsync("/control/faults", new { deviceId = "missing", faultType = "latency" });
        Assert.Equal(HttpStatusCode.NotFound, unknownRes.StatusCode);
    }

    [Fact]
    public async Task StudioLabEndpoints_ApplyScenarioIdempotently_AndInjectInProcessFault()
    {
        await using var factory = new BroadcastApiFactory();
        await factory.InitializeAsync();
        using var client = factory.CreateClient();

        var scenarios = await client.GetFromJsonAsync<List<StudioLabScenario>>("/api/lab/scenarios", JsonOptions);
        Assert.NotNull(scenarios);
        Assert.Contains(scenarios!, s => s.Id == "productora-tv-basica");
        Assert.Contains(scenarios!, s => s.Id == "cadena-broadcast-sdi-ip");

        // Apply twice for idempotency
        var apply1 = await client.PostAsync("/api/lab/scenarios/productora-tv-basica/apply", null);
        Assert.Equal(HttpStatusCode.OK, apply1.StatusCode);
        var res1 = await apply1.Content.ReadFromJsonAsync<LabApplyResult>(JsonOptions);
        Assert.NotNull(res1);
        Assert.True(res1!.DevicesApplied >= 5);
        Assert.True(res1.EdgesApplied >= 4);

        var apply2 = await client.PostAsync("/api/lab/scenarios/productora-tv-basica/apply", null);
        Assert.Equal(HttpStatusCode.OK, apply2.StatusCode);

        // Verify topology & salvos seeded
        var topo = await client.GetFromJsonAsync<TopologyLayout>("/api/topologies/lab-productora-basica", JsonOptions);
        Assert.NotNull(topo);
        Assert.True(topo!.Nodes.Count >= 5);
        Assert.True(topo.Edges.Count >= 4);

        var salvos = await client.GetFromJsonAsync<List<RoutingSalvo>>("/api/salvos", JsonOptions);
        Assert.NotNull(salvos);
        Assert.Contains(salvos!, s => s.Id == "lab-salvo-plato");

        // Inject in-process LOS on cam-1
        var faultRes = await client.PostAsJsonAsync(
            "/api/lab/faults",
            new LabFaultRequest("cam-1", "signal_los"),
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, faultRes.StatusCode);
        var faultResult = await faultRes.Content.ReadFromJsonAsync<LabFaultResult>(JsonOptions);
        Assert.NotNull(faultResult);
        Assert.True(faultResult!.Succeeded);
        Assert.Equal("in-process", faultResult.Target);

        // Audit verification
        var auditApply = await client.GetFromJsonAsync<List<AuditLogEntry>>("/api/audit?action=LAB_APPLY", JsonOptions);
        Assert.Contains(auditApply!, a => a.TargetId == "productora-tv-basica");

        var auditFault = await client.GetFromJsonAsync<List<AuditLogEntry>>("/api/audit?action=LAB_FAULT", JsonOptions);
        Assert.Contains(auditFault!, a => a.TargetId == "cam-1");
    }

    [Fact]
    public async Task StudioLabService_InjectsExternalFaultsViaFakeHttpRestTransport()
    {
        var fakeTransport = new FakeHttpRestTransport();
        var options = new StudioLabOptions
        {
            Enabled = true,
            ScenariosDirectory = Path.Combine(AppContext.BaseDirectory, "simulators", "lab"),
            SimulatorControlBaseUrl = "http://127.0.0.1:8099"
        };

        var connStr = $"Data Source=lab_svc_{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        await using var keepAlive = new SqliteConnection(connStr);
        await keepAlive.OpenAsync();
        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(o => o.UseSqlite(connStr));
        services.AddScoped<ITopologyRepository, SqliteTopologyRepository>();
        services.AddScoped<ISalvoRepository, SqliteSalvoRepository>();
        services.AddSingleton<IDeviceRegistry, InMemoryDeviceRegistry>();
        services.AddSingleton<IEventBus, InMemoryEventBus>();
        await using var sp = services.BuildServiceProvider();
        using var scope = sp.CreateScope();

        var service = new StudioLabService(
            options,
            scope.ServiceProvider.GetRequiredService<IDeviceRegistry>(),
            scope.ServiceProvider.GetRequiredService<ITopologyRepository>(),
            scope.ServiceProvider.GetRequiredService<ISalvoRepository>(),
            deviceManager: null,
            controlTransport: fakeTransport);

        var ok = await service.InjectFaultAsync(new LabFaultRequest("vh-40x40", "latency", LatencyMs: 450));
        Assert.True(ok.Succeeded);
        Assert.Equal("external", ok.Target);
        Assert.Equal("/control/faults", fakeTransport.LastPostPath);
        Assert.Contains("450", fakeTransport.LastPostBody ?? string.Empty);

        fakeTransport.ShouldThrow = true;
        var fail = await service.InjectFaultAsync(new LabFaultRequest("vh-40x40", "drop_connection"));
        Assert.False(fail.Succeeded);
        Assert.Equal("external", fail.Target);
    }

    [Fact]
    public async Task StudioLabEndpoints_DisabledInProduction_AndEnforceRbac()
    {
        // Production: disabled by default -> 404
        await using var prodFactory = new ProductionApiFactory();
        await prodFactory.InitializeAsync();
        using var prodClient = prodFactory.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await prodClient.GetAsync("/api/lab/scenarios")).StatusCode);

        // Development + Auth enabled: RBAC enforcement
        await using var authFactory = new AuthEnabledApiFactory();
        await authFactory.InitializeAsync();
        using var authClient = authFactory.CreateClient();

        var viewerToken = (await (await authClient.PostAsJsonAsync("/api/auth/login", new LoginRequest("viewer", "viewer-pass"), JsonOptions))
            .Content.ReadFromJsonAsync<LoginResponse>(JsonOptions))!.Token;
        var opToken = (await (await authClient.PostAsJsonAsync("/api/auth/login", new LoginRequest("op", "op-pass"), JsonOptions))
            .Content.ReadFromJsonAsync<LoginResponse>(JsonOptions))!.Token;
        var adminToken = (await (await authClient.PostAsJsonAsync("/api/auth/login", new LoginRequest("admin", "admin-pass"), JsonOptions))
            .Content.ReadFromJsonAsync<LoginResponse>(JsonOptions))!.Token;

        authClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", viewerToken);
        Assert.Equal(HttpStatusCode.OK, (await authClient.GetAsync("/api/lab/scenarios")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await authClient.PostAsync("/api/lab/scenarios/productora-tv-basica/apply", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await authClient.PostAsJsonAsync("/api/lab/faults", new LabFaultRequest("vh-40x40", "latency"), JsonOptions)).StatusCode);

        authClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", opToken);
        Assert.Equal(HttpStatusCode.Forbidden, (await authClient.PostAsync("/api/lab/scenarios/productora-tv-basica/apply", null)).StatusCode);
        var opFaultRes = await authClient.PostAsJsonAsync("/api/lab/faults", new LabFaultRequest("vh-40x40", "latency"), JsonOptions);
        Assert.NotEqual(HttpStatusCode.Forbidden, opFaultRes.StatusCode);

        authClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        Assert.Equal(HttpStatusCode.OK, (await authClient.PostAsync("/api/lab/scenarios/productora-tv-basica/apply", null)).StatusCode);
    }
}
