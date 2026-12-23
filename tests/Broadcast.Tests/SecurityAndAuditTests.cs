using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Broadcast.Api.Models;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;
using Broadcast.Infrastructure.History;
using Broadcast.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Broadcast.Tests;

public sealed class AuthEnabledApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string _connectionString = $"Data Source=broadcast_auth_{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
    private SqliteConnection? _keepAlive;

    public Task InitializeAsync()
    {
        _keepAlive = new SqliteConnection(_connectionString);
        return _keepAlive.OpenAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("Simulation:Enabled", "true");
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Simulation:Enabled"] = "true",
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
                ["Auth:Users:2:Role"] = "Admin",
                ["Auth:ApiKeys:0:Name"] = "ci-bot",
                ["Auth:ApiKeys:0:Key"] = "ci-secret-key-12345",
                ["Auth:ApiKeys:0:Role"] = "Operator"
            });
        });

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
        if (_keepAlive is not null)
        {
            await _keepAlive.DisposeAsync();
        }
    }
}

public sealed class SecurityAndAuditTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task SqliteAuditLogRepository_AppendsQueriesAndPurgesByRetentionCutoff()
    {
        var connStr = $"Data Source=audit_test_{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        await using var keepAlive = new SqliteConnection(connStr);
        await keepAlive.OpenAsync();

        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(options => options.UseSqlite(connStr));
        services.AddScoped<ITelemetryHistoryRepository, SqliteTelemetryHistoryRepository>();
        services.AddScoped<IAlarmHistoryRepository, SqliteAlarmHistoryRepository>();
        services.AddScoped<IAuditLogRepository, SqliteAuditLogRepository>();
        await using var sp = services.BuildServiceProvider();

        using (var scope = sp.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.EnsureCreatedAsync();

            var repo = scope.ServiceProvider.GetRequiredService<IAuditLogRepository>();
            var now = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

            await repo.AppendAsync(new AuditLogEntry(0, now.AddDays(-45), "old-op", "Operator", "ROUTE_TAKE", "vh-1", "old", true));
            await repo.AppendAsync(new AuditLogEntry(0, now.AddHours(-1), "alice", "Operator", "ROUTE_TAKE", "vh-1", "dest=0 src=2", true));
            await repo.AppendAsync(new AuditLogEntry(0, now, "bob", "Admin", "CONFIG_UPSERT", "vh-2", "updated", true));

            var recent = await repo.QueryAsync(action: "ROUTE_TAKE", actor: "alice", limit: 10);
            Assert.Single(recent);
            Assert.Equal("alice", recent[0].Actor);
        }

        var cleanup = new RetentionCleanupService(
            sp.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new RetentionOptions { Days = 30 }),
            TimeProvider.System,
            NullLogger<RetentionCleanupService>.Instance);

        var result = await cleanup.RunCleanupOnceAsync();
        Assert.Equal(1, result.DeletedAuditLogEntries);

        using (var scope = sp.CreateScope())
        {
            var repo = scope.ServiceProvider.GetRequiredService<IAuditLogRepository>();
            var remaining = await repo.QueryAsync(limit: 10);
            Assert.Equal(2, remaining.Count);
        }
    }

    [Fact]
    public async Task AuthAndRbac_Enforces401And403ByRole_AndRecordsAuditLogs()
    {
        await using var factory = new AuthEnabledApiFactory();
        await factory.InitializeAsync();
        using var client = factory.CreateClient();

        // Anonymous access to public endpoints succeeds.
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/health")).StatusCode);
        var anonStatus = await client.GetFromJsonAsync<AuthStatusDto>("/api/auth/me", JsonOptions);
        Assert.NotNull(anonStatus);
        Assert.True(anonStatus!.AuthEnabled);
        Assert.False(anonStatus.Authenticated);

        // Unauthenticated protected endpoint -> 401.
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/devices")).StatusCode);

        // Invalid login -> 401.
        var badLogin = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("op", "wrong"), JsonOptions);
        Assert.Equal(HttpStatusCode.Unauthorized, badLogin.StatusCode);

        // Login as viewer, op, admin.
        var viewerLogin = await LoginAsync(client, "viewer", "viewer-pass");
        var opLogin = await LoginAsync(client, "op", "op-pass");
        var adminLogin = await LoginAsync(client, "admin", "admin-pass");

        // Wait for simulated router to start.
        using (var pollReq = CreateAuthRequest(HttpMethod.Get, "/api/devices", viewerLogin.Token))
        {
            var pollResp = await client.SendAsync(pollReq);
            Assert.Equal(HttpStatusCode.OK, pollResp.StatusCode);
        }

        var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (DateTimeOffset.UtcNow < deadline)
        {
            using var req = CreateAuthRequest(HttpMethod.Get, "/api/devices", viewerLogin.Token);
            var devices = await (await client.SendAsync(req)).Content.ReadFromJsonAsync<List<DeviceSummaryDto>>(JsonOptions);
            if (devices is not null && devices.Any(d => d.Id == "sim-router-1" && d.ConnectionState == ConnectionState.Connected))
            {
                break;
            }
            await Task.Delay(25);
        }

        // Viewer: read allowed, take/config forbidden (403).
        using (var viewerTake = CreateAuthJsonRequest(HttpMethod.Post, "/api/devices/sim-router-1/take", new RouteCrosspointRequest(0, 1), viewerLogin.Token))
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(viewerTake)).StatusCode);
        }

        using (var viewerConfig = CreateAuthJsonRequest(HttpMethod.Post, "/api/config/devices", new DeviceConfigurationRequest("d-1", "D1", "SimulatedRouter", "sim", 0), viewerLogin.Token))
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(viewerConfig)).StatusCode);
        }

        // Operator: take + ack allowed, config forbidden (403).
        using (var opTake = CreateAuthJsonRequest(HttpMethod.Post, "/api/devices/sim-router-1/take", new RouteCrosspointRequest(0, 2), opLogin.Token))
        {
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(opTake)).StatusCode);
        }

        var eventBus = factory.Services.GetRequiredService<IEventBus>();
        var now = DateTimeOffset.UtcNow;
        await eventBus.PublishAsync(new AlarmRaisedEvent("sim-server-1", Alarm.Raise("alm-sec-1", "sim-server-1", "TEST", AlarmSeverity.Warning, "Test alarm", now), now));
        await Task.Delay(150);

        using (var opAck = CreateAuthJsonRequest(HttpMethod.Post, "/api/alarms/alm-sec-1/ack", new AcknowledgeAlarmRequest(), opLogin.Token))
        {
            var ackResp = await client.SendAsync(opAck);
            Assert.Equal(HttpStatusCode.OK, ackResp.StatusCode);
            var acked = await ackResp.Content.ReadFromJsonAsync<Alarm>(JsonOptions);
            Assert.Equal("op", acked!.AckedBy);
        }

        using (var opConfig = CreateAuthJsonRequest(HttpMethod.Post, "/api/config/devices", new DeviceConfigurationRequest("d-2", "D2", "SimulatedRouter", "sim", 0), opLogin.Token))
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(opConfig)).StatusCode);
        }

        // API key (Operator) works for GET /api/devices and POST /take.
        using (var keyReq = new HttpRequestMessage(HttpMethod.Post, "/api/devices/sim-router-1/take"))
        {
            keyReq.Headers.Add("X-Api-Key", "ci-secret-key-12345");
            keyReq.Content = JsonContent.Create(new RouteCrosspointRequest(0, 3), options: JsonOptions);
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(keyReq)).StatusCode);
        }

        // Admin: topology + config allowed.
        using (var adminTopo = CreateAuthJsonRequest(HttpMethod.Put, "/api/topology", new SaveTopologyRequest([], []), adminLogin.Token))
        {
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(adminTopo)).StatusCode);
        }

        using (var adminCfg = CreateAuthJsonRequest(HttpMethod.Post, "/api/config/devices", new DeviceConfigurationRequest("cfg-sec-1", "Sec Router", "SimulatedRouter", "sim", 0, Enabled: false), adminLogin.Token))
        {
            Assert.Equal(HttpStatusCode.Created, (await client.SendAsync(adminCfg)).StatusCode);
        }

        // Verify AuditLogs recorded exact actors & actions.
        using (var auditReq = CreateAuthRequest(HttpMethod.Get, "/api/audit?limit=50", adminLogin.Token))
        {
            var auditResp = await client.SendAsync(auditReq);
            Assert.Equal(HttpStatusCode.OK, auditResp.StatusCode);
            var entries = await auditResp.Content.ReadFromJsonAsync<List<AuditLogEntry>>(JsonOptions);
            Assert.NotNull(entries);
            Assert.Contains(entries!, e => e.Action == "ROUTE_TAKE" && e.Actor == "op" && e.Role == "Operator");
            Assert.Contains(entries!, e => e.Action == "ALARM_ACK" && e.Actor == "op");
            Assert.Contains(entries!, e => e.Action == "ROUTE_TAKE" && e.Actor == "ci-bot");
            Assert.Contains(entries!, e => e.Action == "TOPOLOGY_SAVE" && e.Actor == "admin" && e.Role == "Admin");
            Assert.Contains(entries!, e => e.Action == "CONFIG_UPSERT" && e.Actor == "admin" && e.TargetId == "cfg-sec-1");
        }

        // SignalR rejects unauthenticated connection, accepts valid ?access_token=.
        var hubUrl = new Uri(factory.Server.BaseAddress, "/hubs/monitoring");
        await using (var unauthHub = new HubConnectionBuilder()
            .WithUrl(hubUrl, options =>
            {
                options.Transports = HttpTransportType.LongPolling;
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
            })
            .Build())
        {
            await Assert.ThrowsAnyAsync<Exception>(() => unauthHub.StartAsync());
        }

        await using (var authHub = new HubConnectionBuilder()
            .WithUrl(hubUrl, options =>
            {
                options.Transports = HttpTransportType.LongPolling;
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                options.AccessTokenProvider = () => Task.FromResult<string?>(viewerLogin.Token);
            })
            .Build())
        {
            await authHub.StartAsync();
            Assert.Equal(HubConnectionState.Connected, authHub.State);
        }
    }

    private static async Task<LoginResponse> LoginAsync(HttpClient client, string username, string password)
    {
        var resp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(username, password), JsonOptions);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var login = await resp.Content.ReadFromJsonAsync<LoginResponse>(JsonOptions);
        Assert.NotNull(login);
        Assert.False(string.IsNullOrWhiteSpace(login!.Token));
        return login;
    }

    private static HttpRequestMessage CreateAuthRequest(HttpMethod method, string url, string token)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return req;
    }

    private static HttpRequestMessage CreateAuthJsonRequest<T>(HttpMethod method, string url, T body, string token)
    {
        var req = CreateAuthRequest(method, url, token);
        req.Content = JsonContent.Create(body, options: JsonOptions);
        return req;
    }
}
