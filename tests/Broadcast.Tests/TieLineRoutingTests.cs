using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Broadcast.Api.Models;
using Broadcast.Contracts;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;
using Broadcast.Drivers.Simulation;
using Broadcast.Infrastructure.Messaging;
using Broadcast.Infrastructure.Persistence;
using Broadcast.Infrastructure.Routing;
using Broadcast.Infrastructure.Runtime;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Broadcast.Tests;

public sealed class TieLineRoutingTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private sealed class FailingRouterDriver(Device device, bool failTake, int initialSourceForDest0 = 1) : IDeviceDriver, IRouterControl
    {
        private readonly Dictionary<int, Crosspoint> _xpts = new()
        {
            [0] = new Crosspoint(device.Id, 0, initialSourceForDest0, "Video", false, DateTimeOffset.UtcNow),
            [1] = new Crosspoint(device.Id, 1, 0, "Video", false, DateTimeOffset.UtcNow),
            [2] = new Crosspoint(device.Id, 2, 0, "Video", false, DateTimeOffset.UtcNow)
        };

        public Device Device { get; } = device;
        public ConnectionState ConnectionState => ConnectionState.Connected;

        public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<CommandResult> ExecuteCommandAsync(Command command, CancellationToken cancellationToken = default) =>
            Task.FromResult(new CommandResult(command.Id, true, "ok", DateTimeOffset.UtcNow));

        public Task<IReadOnlyList<RouterPort>> GetPortsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<RouterPort>>(
            [
                new RouterPort(0, "In 0", RouterPortDirection.Input, "Video"),
                new RouterPort(1, "In 1", RouterPortDirection.Input, "Video"),
                new RouterPort(2, "In 2", RouterPortDirection.Input, "Video"),
                new RouterPort(0, "Out 0", RouterPortDirection.Output, "Video"),
                new RouterPort(1, "Out 1", RouterPortDirection.Output, "Video"),
                new RouterPort(2, "Out 2", RouterPortDirection.Output, "Video")
            ]);

        public Task<IReadOnlyList<Crosspoint>> GetCrosspointsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Crosspoint>>(_xpts.Values.ToArray());

        public Task<Crosspoint> RouteAsync(int destinationIndex, int sourceIndex, string level = "Video", CancellationToken cancellationToken = default)
        {
            if (failTake)
            {
                throw new InvalidOperationException($"Router {Device.Id} rejected route.");
            }

            var updated = new Crosspoint(Device.Id, destinationIndex, sourceIndex, level, false, DateTimeOffset.UtcNow);
            _xpts[destinationIndex] = updated;
            return Task.FromResult(updated);
        }

        public Task<Crosspoint> TakeAsync(int destinationIndex, int sourceIndex, string level = "Video", CancellationToken cancellationToken = default) =>
            RouteAsync(destinationIndex, sourceIndex, level, cancellationToken);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public void Resolver_HandlesSingleHopMultiHopLockedFallbackNoPathAndCycles()
    {
        var emptyXpts = new Dictionary<string, IReadOnlyList<Crosspoint>>();
        var emptyPorts = new Dictionary<string, IReadOnlyList<RouterPort>>();
        var now = DateTimeOffset.UtcNow;

        // Single router direct hop.
        var directLayout = new TopologyLayout([], [], now);
        var directPlan = TieLinePathResolver.Resolve(
            directLayout, emptyXpts, emptyPorts,
            new TieLineRouteRequest("default", "rtr-a", 3, "rtr-a", 1, "Video"));
        Assert.True(directPlan.Succeeded);
        Assert.Equal(1, directPlan.TotalHops);
        Assert.Equal(3, directPlan.Hops[0].SourcePortIndex);
        Assert.Equal(1, directPlan.Hops[0].DestinationPortIndex);

        // Two-hop with primary tie-line locked -> selects backup free tie-line.
        var twoHopLayout = new TopologyLayout(
            [
                new TopologyNodePosition("rtr-a", 0, 0),
                new TopologyNodePosition("rtr-b", 300, 0)
            ],
            [
                new TopologyEdge("tl-locked", "rtr-a", "rtr-b", "TL 1", SignalType.Sdi, SourcePortIndex: 0, TargetPortIndex: 0, Level: "Video"),
                new TopologyEdge("tl-free", "rtr-a", "rtr-b", "TL 2", SignalType.Sdi, SourcePortIndex: 2, TargetPortIndex: 1, Level: "Video")
            ],
            now);

        var xptsWithLock = new Dictionary<string, IReadOnlyList<Crosspoint>>
        {
            ["rtr-a"] = [new Crosspoint("rtr-a", 0, 0, "Video", IsLocked: true)]
        };
        var twoHopPlan = TieLinePathResolver.Resolve(
            twoHopLayout, xptsWithLock, emptyPorts,
            new TieLineRouteRequest("default", "rtr-a", 4, "rtr-b", 5, "Video"));
        Assert.True(twoHopPlan.Succeeded);
        Assert.Equal(2, twoHopPlan.TotalHops);
        Assert.Equal("rtr-a", twoHopPlan.Hops[0].DeviceId);
        Assert.Equal(4, twoHopPlan.Hops[0].SourcePortIndex);
        Assert.Equal(2, twoHopPlan.Hops[0].DestinationPortIndex);
        Assert.Equal("rtr-b", twoHopPlan.Hops[1].DeviceId);
        Assert.Equal(1, twoHopPlan.Hops[1].SourcePortIndex);
        Assert.Equal(5, twoHopPlan.Hops[1].DestinationPortIndex);

        // Three-hop: rtr-a -> rtr-mid -> rtr-b.
        var threeHopLayout = new TopologyLayout(
            [
                new TopologyNodePosition("rtr-a", 0, 0),
                new TopologyNodePosition("rtr-mid", 200, 0),
                new TopologyNodePosition("rtr-b", 400, 0)
            ],
            [
                new TopologyEdge("e1", "rtr-a", "rtr-mid", "TL A-M", SignalType.Sdi, 1, 2, "Video"),
                new TopologyEdge("e2", "rtr-mid", "rtr-b", "TL M-B", SignalType.Sdi, 3, 4, "Video")
            ],
            now);
        var threeHopPlan = TieLinePathResolver.Resolve(
            threeHopLayout, emptyXpts, emptyPorts,
            new TieLineRouteRequest("default", "rtr-a", 0, "rtr-b", 7, "Video"));
        Assert.True(threeHopPlan.Succeeded);
        Assert.Equal(3, threeHopPlan.TotalHops);

        // Target destination locked -> fails cleanly.
        var targetLockedXpts = new Dictionary<string, IReadOnlyList<Crosspoint>>
        {
            ["rtr-b"] = [new Crosspoint("rtr-b", 5, 0, "Video", IsLocked: true)]
        };
        var lockedTargetPlan = TieLinePathResolver.Resolve(
            twoHopLayout, targetLockedXpts, emptyPorts,
            new TieLineRouteRequest("default", "rtr-a", 4, "rtr-b", 5, "Video"));
        Assert.False(lockedTargetPlan.Succeeded);
        Assert.Contains("locked", lockedTargetPlan.Error ?? string.Empty, StringComparison.OrdinalIgnoreCase);

        // Cycle with no path to rtr-c terminates cleanly without looping.
        var cycleLayout = new TopologyLayout(
            [
                new TopologyNodePosition("rtr-a", 0, 0),
                new TopologyNodePosition("rtr-b", 200, 0),
                new TopologyNodePosition("rtr-c", 400, 0)
            ],
            [
                new TopologyEdge("c1", "rtr-a", "rtr-b", "TL A-B", SignalType.Sdi, 0, 0, "Video"),
                new TopologyEdge("c2", "rtr-b", "rtr-a", "TL B-A", SignalType.Sdi, 0, 0, "Video")
            ],
            now);
        var noPathPlan = TieLinePathResolver.Resolve(
            cycleLayout, emptyXpts, emptyPorts,
            new TieLineRouteRequest("default", "rtr-a", 0, "rtr-c", 0, "Video"));
        Assert.False(noPathPlan.Succeeded);
        Assert.NotNull(noPathPlan.Error);
    }

    [Fact]
    public async Task TieLineRoutingService_ExecutesMultiHop_AndRollsBackWhenSecondHopFails()
    {
        var connStr = $"Data Source=tieline_{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        await using var keepAlive = new SqliteConnection(connStr);
        await keepAlive.OpenAsync();

        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connStr).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();

        ITopologyRepository topoRepo = new SqliteTopologyRepository(db);
        await topoRepo.SaveAsync(new TopologyLayout(
            [
                new TopologyNodePosition("rtr-a", 0, 0),
                new TopologyNodePosition("rtr-b", 300, 0)
            ],
            [
                new TopologyEdge("tl-1", "rtr-a", "rtr-b", "Tie 1", SignalType.Sdi, SourcePortIndex: 0, TargetPortIndex: 1, Level: "Video")
            ],
            DateTimeOffset.UtcNow));

        var registry = new InMemoryDeviceRegistry();
        var stateStore = new InMemoryMonitoringStateStore();
        var rtrA = new FailingRouterDriver(new Device("rtr-a", "Router A", "VideoRouter", "Simulated", "sim:0"), failTake: false, initialSourceForDest0: 2);
        var rtrB = new FailingRouterDriver(new Device("rtr-b", "Router B", "VideoRouter", "Simulated", "sim:1"), failTake: true);
        registry.Register(rtrA);
        registry.Register(rtrB);

        ITieLineRoutingService service = new TieLineRoutingService(topoRepo, registry, stateStore, TimeProvider.System);
        var req = new TieLineRouteRequest("default", "rtr-a", 1, "rtr-b", 2, "Video");

        var failResult = await service.ExecuteRouteAsync(req);
        Assert.False(failResult.AllSucceeded);
        Assert.True(failResult.RolledBack);

        // Hop 1 on rtr-a must be rolled back to its original source (2).
        var rtrAXpts = await rtrA.GetCrosspointsAsync();
        Assert.Equal(2, rtrAXpts.Single(c => c.DestinationIndex == 0).SourceIndex);

        // Now replace rtr-b with healthy router -> full multi-hop succeeds!
        var rtrBOk = new FailingRouterDriver(new Device("rtr-b", "Router B", "VideoRouter", "Simulated", "sim:1"), failTake: false);
        registry.Register(rtrBOk);

        var okResult = await service.ExecuteRouteAsync(req);
        Assert.True(okResult.AllSucceeded);
        Assert.False(okResult.RolledBack);
        Assert.Equal(1, (await rtrA.GetCrosspointsAsync()).Single(c => c.DestinationIndex == 0).SourceIndex);
        Assert.Equal(1, (await rtrBOk.GetCrosspointsAsync()).Single(c => c.DestinationIndex == 2).SourceIndex);
    }

    [Fact]
    public async Task TieLineApiEndpoints_PlanExecuteRbacConflictAndAudit()
    {
        await using var factory = new AuthEnabledApiFactory();
        await factory.InitializeAsync();
        using var client = factory.CreateClient();

        var registry = factory.Services.GetRequiredService<IDeviceRegistry>();
        var eventBus = factory.Services.GetRequiredService<IEventBus>();
        await using var rtrA = new SimulatedRouterDriver(new Device("tl-rtr-a", "TL Router A", "VideoRouter", "Simulated", "sim:10"), eventBus);
        await using var rtrB = new SimulatedRouterDriver(new Device("tl-rtr-b", "TL Router B", "VideoRouter", "Simulated", "sim:11"), eventBus);
        await rtrA.StartAsync();
        await rtrB.StartAsync();
        registry.Register(rtrA);
        registry.Register(rtrB);

        var viewerToken = await LoginAsync(client, "viewer", "viewer-pass");
        var opToken = await LoginAsync(client, "op", "op-pass");
        var adminToken = await LoginAsync(client, "admin", "admin-pass");

        // Admin saves topology with locked tie-line (Out 7 -> In 0) and free tie-line (Out 2 -> In 1).
        SetBearer(client, adminToken);
        var topoResp = await client.PutAsJsonAsync(
            "/api/topologies/tl-view",
            new SaveTopologyRequest(
                Nodes:
                [
                    new TopologyNodePosition("tl-rtr-a", 0, 0),
                    new TopologyNodePosition("tl-rtr-b", 350, 0)
                ],
                Edges:
                [
                    new TopologyEdge("tl-locked", "tl-rtr-a", "tl-rtr-b", "AUX 6 Locked", SignalType.Sdi, 7, 0, "Video"),
                    new TopologyEdge("tl-free", "tl-rtr-a", "tl-rtr-b", "Tie Free", SignalType.Sdi, 2, 1, "Video")
                ],
                Name: "TieLine Test"),
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, topoResp.StatusCode);

        var req = new TieLineRouteRequest("tl-view", "tl-rtr-a", 4, "tl-rtr-b", 3, "Video");

        // Viewer can plan (picks free tie-line 2 -> 1), cannot execute (403).
        SetBearer(client, viewerToken);
        var planResp = await client.PostAsJsonAsync("/api/routing/tieline/plan", req, JsonOptions);
        Assert.Equal(HttpStatusCode.OK, planResp.StatusCode);
        var plan = await planResp.Content.ReadFromJsonAsync<TieLineRoutePlan>(JsonOptions);
        Assert.True(plan!.Succeeded);
        Assert.Equal(2, plan.TotalHops);
        Assert.Equal(2, plan.Hops[0].DestinationPortIndex);
        Assert.Equal(1, plan.Hops[1].SourcePortIndex);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/routing/tieline/execute", req, JsonOptions)).StatusCode);

        // Operator executes multi-hop take -> 200 OK + audit log.
        SetBearer(client, opToken);
        var execResp = await client.PostAsJsonAsync("/api/routing/tieline/execute", req, JsonOptions);
        Assert.Equal(HttpStatusCode.OK, execResp.StatusCode);
        var execResult = await execResp.Content.ReadFromJsonAsync<TieLineExecutionResult>(JsonOptions);
        Assert.True(execResult!.AllSucceeded);

        Assert.Equal(4, (await rtrA.GetCrosspointsAsync()).Single(c => c.DestinationIndex == 2).SourceIndex);
        Assert.Equal(1, (await rtrB.GetCrosspointsAsync()).Single(c => c.DestinationIndex == 3).SourceIndex);

        // Locked target (dest 7 = AUX 6) -> 409 Conflict.
        var lockedResp = await client.PostAsJsonAsync(
            "/api/routing/tieline/execute",
            req with { TargetPortIndex = 7 },
            JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, lockedResp.StatusCode);

        SetBearer(client, adminToken);
        var audits = await client.GetFromJsonAsync<List<AuditLogEntry>>("/api/audit?limit=50", JsonOptions);
        Assert.Contains(audits!, a => a.Action == "TIELINE_ROUTE_EXECUTE" && a.Actor == "op");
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
