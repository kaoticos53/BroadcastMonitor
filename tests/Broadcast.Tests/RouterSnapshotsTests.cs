using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Broadcast.Api.Models;
using Broadcast.Contracts;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;
using Broadcast.Drivers.Videohub;
using Broadcast.Infrastructure.Messaging;
using Broadcast.Infrastructure.Persistence;
using Broadcast.Infrastructure.Routing;
using Broadcast.Infrastructure.Runtime;
using Broadcast.Tests.Fakes;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Broadcast.Tests;

public sealed class RouterSnapshotsTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private static FakeTransport CreateAckingVideohubTransport()
    {
        var transport = new FakeTransport();
        transport.OnSendAsync = (bytes, _) =>
        {
            var text = Encoding.UTF8.GetString(bytes);
            if (text.StartsWith("VIDEO OUTPUT ROUTING:\n", StringComparison.Ordinal) ||
                text.StartsWith("VIDEO MONITORING OUTPUT ROUTING:\n", StringComparison.Ordinal) ||
                text.StartsWith("SERIAL PORT ROUTING:\n", StringComparison.Ordinal) ||
                text.StartsWith("VIDEO OUTPUT LOCKS:\n", StringComparison.Ordinal) ||
                text.StartsWith("MONITORING OUTPUT LOCKS:\n", StringComparison.Ordinal) ||
                text.StartsWith("SERIAL PORT LOCKS:\n", StringComparison.Ordinal))
            {
                // Echo block before ACK so VideohubDriver updates crosspoints/locks immediately.
                transport.EnqueueIncoming(Encoding.UTF8.GetBytes(text + "ACK\n\n"));
            }
            else if (text.StartsWith("INPUT LABELS:\n", StringComparison.Ordinal) ||
                     text.StartsWith("OUTPUT LABELS:\n", StringComparison.Ordinal) ||
                     text.StartsWith("MONITORING OUTPUT LABELS:\n", StringComparison.Ordinal) ||
                     text.StartsWith("SERIAL PORT LABELS:\n", StringComparison.Ordinal) ||
                     text.StartsWith("CONFIGURATION:\n", StringComparison.Ordinal) ||
                     text.StartsWith("SERIAL PORT DIRECTIONS:\n", StringComparison.Ordinal))
            {
                transport.EnqueueIncoming(Encoding.UTF8.GetBytes("ACK\n\n"));
            }
            return Task.CompletedTask;
        };
        return transport;
    }

    private const string InitialDump =
        "PROTOCOL PREAMBLE:\nVersion: 2.8\n\n" +
        "VIDEOHUB DEVICE:\nModel name: Smart Videohub 12x12\nVideo inputs: 2\nVideo outputs: 2\nSerial ports: 1\n\n" +
        "CONFIGURATION:\nTake Mode: false\n\n" +
        "INPUT LABELS:\n0 Cam 1\n1 Cam 2\n\n" +
        "OUTPUT LABELS:\n0 PGM\n1 PVW\n\n" +
        "VIDEO OUTPUT ROUTING:\n0 0\n1 1\n\n" +
        "VIDEO OUTPUT LOCKS:\n0 U\n1 U\n\n" +
        "SERIAL PORT DIRECTIONS:\n0 auto\n\n" +
        "END PRELUDE:\n\n";

    [Fact]
    public void DiffCalculator_DetectsNoDrift_AndAllCategoriesOfDrift()
    {
        var now = new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
        var ports = new List<RouterPort>
        {
            new(0, "Cam 1", RouterPortDirection.Input, "Video"),
            new(0, "PGM", RouterPortDirection.Output, "Video", IsLocked: false, LockOwnership: RouterLockOwnership.Unlocked)
        };
        var xpts = new List<Crosspoint>
        {
            new("vh-1", 0, 0, "Video", IsLocked: false, UpdatedAt: now, LockOwnership: RouterLockOwnership.Unlocked)
        };
        var cfg = new RouterConfigurationSnapshot(
            "vh-1", "Smart Videohub 12x12", null, "2.8", false,
            new Dictionary<int, bool>(),
            new Dictionary<int, PortHardwareStatus>(),
            new Dictionary<int, PortHardwareStatus>(),
            new Dictionary<int, SerialPortDirection> { [0] = SerialPortDirection.Auto },
            new Dictionary<int, RouterLockOwnership> { [0] = RouterLockOwnership.Unlocked },
            new Dictionary<int, RouterLockOwnership>(),
            new Dictionary<int, RouterLockOwnership>(),
            true, now);

        var snapshot = new RouterSnapshot("snap-1", "vh-1", "Baseline", "Base", now, ports, xpts, cfg);

        var cleanDiff = RouterSnapshotDiffCalculator.Calculate(snapshot, ports, xpts, cfg, now);
        Assert.False(cleanDiff.HasDrift);
        Assert.Empty(cleanDiff.Items);

        // Mutate every tracked category.
        var driftedPorts = new List<RouterPort>
        {
            new(0, "Cam 1 Renamed", RouterPortDirection.Input, "Video"),
            new(0, "PGM", RouterPortDirection.Output, "Video", IsLocked: true, LockOwnership: RouterLockOwnership.Owned)
        };
        var driftedXpts = new List<Crosspoint>
        {
            new("vh-1", 0, 1, "Video", IsLocked: true, UpdatedAt: now, LockOwnership: RouterLockOwnership.Owned)
        };
        var driftedCfg = cfg with
        {
            TakeMode = true,
            SerialPortDirections = new Dictionary<int, SerialPortDirection> { [0] = SerialPortDirection.Control },
            VideoOutputLocks = new Dictionary<int, RouterLockOwnership> { [0] = RouterLockOwnership.Owned }
        };

        var drift = RouterSnapshotDiffCalculator.Calculate(snapshot, driftedPorts, driftedXpts, driftedCfg, now.AddMinutes(1));
        Assert.True(drift.HasDrift);
        Assert.Contains(drift.Items, i => i.Category == "Label");
        Assert.Contains(drift.Items, i => i.Category == "Crosspoint");
        Assert.Contains(drift.Items, i => i.Category == "Lock");
        Assert.Contains(drift.Items, i => i.Category == "TakeMode");
        Assert.Contains(drift.Items, i => i.Category == "SerialDirection");
    }

    [Fact]
    public async Task SqliteRouterSnapshotRepository_CrudAndFilterByDevice_WorksInMemory()
    {
        var connStr = $"Data Source=snap_repo_{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        await using var keepAlive = new SqliteConnection(connStr);
        await keepAlive.OpenAsync();

        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connStr).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();

        IRouterSnapshotRepository repo = new SqliteRouterSnapshotRepository(db);
        var now = DateTimeOffset.UtcNow;

        await repo.UpsertAsync(new RouterSnapshot("s1", "vh-1", "Show A", null, now, [], [], null));
        await repo.UpsertAsync(new RouterSnapshot("s2", "vh-2", "Show B", null, now, [], [], null));

        var vh1List = await repo.GetByDeviceAsync("vh-1");
        Assert.Single(vh1List);
        Assert.Equal("Show A", vh1List[0].Name);

        Assert.NotNull(await repo.GetByIdAsync("s1"));
        Assert.True(await repo.DeleteAsync("s1"));
        Assert.False(await repo.DeleteAsync("s1"));
        Assert.Null(await repo.GetByIdAsync("s1"));
    }

    [Fact]
    public async Task RouterSnapshotService_DiffAndSelectiveRestore_WorksOnVideohubDriver()
    {
        var connStr = $"Data Source=snap_svc_{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        await using var keepAlive = new SqliteConnection(connStr);
        await keepAlive.OpenAsync();

        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connStr).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();

        using var eventBus = new InMemoryEventBus();
        var registry = new InMemoryDeviceRegistry();
        await using var transport = CreateAckingVideohubTransport();
        var device = new Device("vh-snap", "VH Snap", "VideoRouter", "Videohub", "127.0.0.1:9990");
        await using var driver = new VideohubDriver(device, transport, eventBus);
        await driver.StartAsync();
        registry.Register(driver);

        transport.EnqueueIncoming(Encoding.UTF8.GetBytes(InitialDump));
        var deadline = DateTimeOffset.UtcNow.AddSeconds(3);
        while (DateTimeOffset.UtcNow < deadline && !(await driver.GetConfigurationAsync()).InitialDumpCompleted)
        {
            await Task.Delay(15);
        }

        IRouterSnapshotRepository repo = new SqliteRouterSnapshotRepository(db);
        IRouterSnapshotService service = new RouterSnapshotService(repo, registry, TimeProvider.System);

        var baseline = await service.CaptureAsync("vh-snap", "Baseline", "Before edits");

        // Mutate label, route, take mode, and serial direction.
        await driver.SetPortLabelAsync(RouterPortDirection.Input, 0, "Cam 1 Changed", "Video");
        await driver.RouteAsync(0, 1, "Video");
        await driver.SetTakeModeAsync(true);
        await driver.SetSerialPortDirectionAsync(0, SerialPortDirection.Control);

        var driftBefore = await service.DiffAsync("vh-snap", baseline.Id);
        Assert.True(driftBefore.HasDrift);

        // Selective restore: Labels ONLY.
        var labelRestore = await service.RestoreAsync("vh-snap", baseline.Id, RouterRestoreScope.Labels);
        Assert.True(labelRestore.Succeeded);
        Assert.Contains(await driver.GetPortsAsync(), p => p.Direction == RouterPortDirection.Input && p.Index == 0 && p.Label == "Cam 1");
        Assert.Equal(1, (await driver.GetCrosspointsAsync()).Single(c => c.DestinationIndex == 0).SourceIndex);
        Assert.True((await driver.GetConfigurationAsync()).TakeMode);

        // Full restore: All -> zero drift remaining.
        var fullRestore = await service.RestoreAsync("vh-snap", baseline.Id, RouterRestoreScope.All, forceUnlock: true);
        Assert.True(fullRestore.Succeeded);
        var driftAfter = await service.DiffAsync("vh-snap", baseline.Id);
        Assert.False(driftAfter.HasDrift);
    }

    [Fact]
    public async Task RouterSnapshotsApi_EnforcesRbacErrorsAndAudit()
    {
        await using var factory = new AuthEnabledApiFactory();
        await factory.InitializeAsync();
        using var client = factory.CreateClient();

        var registry = factory.Services.GetRequiredService<IDeviceRegistry>();
        var eventBus = factory.Services.GetRequiredService<IEventBus>();
        await using var transport = CreateAckingVideohubTransport();
        var device = new Device("vh-api-snap", "VH API Snap", "VideoRouter", "Videohub", "127.0.0.1:9990");
        await using var driver = new VideohubDriver(device, transport, eventBus);
        await driver.StartAsync();
        registry.Register(driver);

        transport.EnqueueIncoming(Encoding.UTF8.GetBytes(InitialDump));
        var deadline = DateTimeOffset.UtcNow.AddSeconds(3);
        while (DateTimeOffset.UtcNow < deadline && !(await driver.GetConfigurationAsync()).InitialDumpCompleted)
        {
            await Task.Delay(15);
        }

        var viewerToken = await LoginAsync(client, "viewer", "viewer-pass");
        var adminToken = await LoginAsync(client, "admin", "admin-pass");

        // Admin captures snapshot -> 201 Created.
        SetBearer(client, adminToken);
        var capResp = await client.PostAsJsonAsync(
            "/api/devices/vh-api-snap/snapshots",
            new CaptureRouterSnapshotRequest("Pre-Show"),
            JsonOptions);
        Assert.Equal(HttpStatusCode.Created, capResp.StatusCode);
        var snapshot = await capResp.Content.ReadFromJsonAsync<RouterSnapshot>(JsonOptions);
        Assert.NotNull(snapshot);

        // Error checks: 404 missing device/snapshot, 400 non-router device.
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/devices/missing-dev/snapshots/s/diff")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/devices/sim-server-1/snapshots", new CaptureRouterSnapshotRequest("Bad"), JsonOptions)).StatusCode);

        // Viewer can list and diff, forbidden on capture/restore/delete.
        SetBearer(client, viewerToken);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/devices/vh-api-snap/snapshots")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/devices/vh-api-snap/snapshots/{snapshot!.Id}/diff")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/devices/vh-api-snap/snapshots", new CaptureRouterSnapshotRequest("No"), JsonOptions)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync($"/api/devices/vh-api-snap/snapshots/{snapshot.Id}/restore", new RestoreRouterSnapshotRequest(), JsonOptions)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.DeleteAsync($"/api/devices/vh-api-snap/snapshots/{snapshot.Id}")).StatusCode);

        // Admin restores and deletes + checks audit logs.
        SetBearer(client, adminToken);
        var restoreResp = await client.PostAsJsonAsync(
            $"/api/devices/vh-api-snap/snapshots/{snapshot.Id}/restore",
            new RestoreRouterSnapshotRequest(RouterRestoreScope.All, ForceUnlock: false),
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, restoreResp.StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/devices/vh-api-snap/snapshots/{snapshot.Id}")).StatusCode);

        var audits = await client.GetFromJsonAsync<List<AuditLogEntry>>("/api/audit?limit=50", JsonOptions);
        Assert.Contains(audits!, a => a.Action == "ROUTER_SNAPSHOT_CAPTURE" && a.TargetId == "vh-api-snap");
        Assert.Contains(audits!, a => a.Action == "ROUTER_SNAPSHOT_RESTORE" && a.TargetId == "vh-api-snap");
        Assert.Contains(audits!, a => a.Action == "ROUTER_SNAPSHOT_DELETE" && a.TargetId == "vh-api-snap");
    }

    private static async Task<string> LoginAsync(HttpClient client, string username, string password)
    {
        var resp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(username, password), JsonOptions);
        resp.EnsureSuccessStatusCode();
        var body = await resp.Content.ReadFromJsonAsync<LoginResponse>(JsonOptions);
        return body!.Token;
    }

    private static void SetBearer(HttpClient client, string token) =>
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
}
