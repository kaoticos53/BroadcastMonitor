using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Broadcast.Api.Hubs;
using Broadcast.Api.Models;
using Broadcast.Contracts;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;
using Broadcast.Drivers.Videohub;
using Broadcast.Infrastructure.Persistence;
using Broadcast.Tests.Fakes;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Broadcast.Tests;

public sealed class TopologyTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task TopologyRepository_ReturnsEmptyWhenUnset_AndPersistsUpdates()
    {
        var connString = $"Data Source=broadcast_topo_{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        await using var keepAlive = new SqliteConnection(connString);
        await keepAlive.OpenAsync();

        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(options => options.UseSqlite(connString));
        services.AddScoped<ITopologyRepository, SqliteTopologyRepository>();
        await using var provider = services.BuildServiceProvider();

        await using (var scope = provider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.EnsureCreatedAsync();

            var repo = scope.ServiceProvider.GetRequiredService<ITopologyRepository>();
            var empty = await repo.GetAsync();
            Assert.Empty(empty.Nodes);
            Assert.Empty(empty.Edges);
        }

        var updatedAt = new DateTimeOffset(2026, 12, 20, 16, 0, 0, TimeSpan.Zero);
        var initialLayout = new TopologyLayout(
            Nodes:
            [
                new TopologyNodePosition("dev-1", 100.5, 220.25),
                new TopologyNodePosition("dev-2", 420.0, 220.25)
            ],
            Edges:
            [
                new TopologyEdge("edge-1", "dev-1", "dev-2", "SDI Main")
            ],
            UpdatedAt: updatedAt);

        await using (var scope = provider.CreateAsyncScope())
        {
            var repo = scope.ServiceProvider.GetRequiredService<ITopologyRepository>();
            var saved = await repo.SaveAsync(initialLayout);
            Assert.Equal(2, saved.Nodes.Count);
            Assert.Single(saved.Edges);
        }

        await using (var scope = provider.CreateAsyncScope())
        {
            var repo = scope.ServiceProvider.GetRequiredService<ITopologyRepository>();
            var loaded = await repo.GetAsync();
            Assert.Equal(2, loaded.Nodes.Count);
            Assert.Contains(loaded.Nodes, n => n.DeviceId == "dev-1" && Math.Abs(n.X - 100.5) < 0.001 && Math.Abs(n.Y - 220.25) < 0.001);
            Assert.Single(loaded.Edges);
            Assert.Equal("SDI Main", loaded.Edges[0].Label);
            Assert.Equal(updatedAt, loaded.UpdatedAt);
        }

        var nextLayout = new TopologyLayout(
            Nodes: [new TopologyNodePosition("dev-1", 300.0, 150.0)],
            Edges: [],
            UpdatedAt: updatedAt.AddMinutes(5));

        await using (var scope = provider.CreateAsyncScope())
        {
            var repo = scope.ServiceProvider.GetRequiredService<ITopologyRepository>();
            await repo.SaveAsync(nextLayout);
            var reloaded = await repo.GetAsync();
            Assert.Single(reloaded.Nodes);
            Assert.Equal(300.0, reloaded.Nodes[0].X);
            Assert.Empty(reloaded.Edges);
            Assert.Equal(updatedAt.AddMinutes(5), reloaded.UpdatedAt);
        }
    }

    [Fact]
    public async Task TopologyEndpoints_GetAndPut_PersistAndValidateLayout()
    {
        await using var factory = new BroadcastApiFactory();
        await factory.InitializeAsync();
        using var client = factory.CreateClient();

        // Initial GET returns empty layout.
        var initial = await client.GetFromJsonAsync<TopologyLayout>("/api/topology", JsonOptions);
        Assert.NotNull(initial);
        Assert.Empty(initial!.Nodes);
        Assert.Empty(initial.Edges);

        // Valid PUT saves layout.
        var putRequest = new SaveTopologyRequest(
            Nodes:
            [
                new TopologyNodePosition("sim-router-1", 120, 80),
                new TopologyNodePosition("sim-server-1", 460, 180)
            ],
            Edges:
            [
                new TopologyEdge("e1", "sim-router-1", "sim-server-1", "PGM"),
                new TopologyEdge("e2", "sim-server-1", "sim-router-1", "Mon")
            ]);

        var putResponse = await client.PutAsJsonAsync("/api/topology", putRequest, JsonOptions);
        Assert.Equal(HttpStatusCode.OK, putResponse.StatusCode);

        var saved = await putResponse.Content.ReadFromJsonAsync<TopologyLayout>(JsonOptions);
        Assert.NotNull(saved);
        Assert.Equal(2, saved!.Nodes.Count);
        Assert.Equal(2, saved.Edges.Count);

        var fetched = await client.GetFromJsonAsync<TopologyLayout>("/api/topology", JsonOptions);
        Assert.NotNull(fetched);
        Assert.Equal(2, fetched!.Nodes.Count);
        Assert.Equal(2, fetched.Edges.Count);
        Assert.Contains(fetched.Edges, e => e.Id == "e1" && e.Label == "PGM");

        // Second PUT overwrites atomically (moved node, removed edge).
        var overwriteRequest = new SaveTopologyRequest(
            Nodes:
            [
                new TopologyNodePosition("sim-router-1", 250, 95),
                new TopologyNodePosition("sim-server-1", 520, 210)
            ],
            Edges:
            [
                new TopologyEdge("e1", "sim-router-1", "sim-server-1", "PGM")
            ]);

        var overwriteResponse = await client.PutAsJsonAsync("/api/topology", overwriteRequest, JsonOptions);
        Assert.Equal(HttpStatusCode.OK, overwriteResponse.StatusCode);

        var afterOverwrite = await client.GetFromJsonAsync<TopologyLayout>("/api/topology", JsonOptions);
        Assert.NotNull(afterOverwrite);
        Assert.Contains(afterOverwrite!.Nodes, n => n.DeviceId == "sim-router-1" && n.X == 250 && n.Y == 95);
        Assert.Single(afterOverwrite.Edges);

        // Validation: empty DeviceId -> 400 BadRequest.
        var badNodeResponse = await client.PutAsJsonAsync(
            "/api/topology",
            new SaveTopologyRequest([new TopologyNodePosition("", 10, 20)], []),
            JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, badNodeResponse.StatusCode);

        // Validation: empty SourceDeviceId -> 400 BadRequest.
        var badEdgeResponse = await client.PutAsJsonAsync(
            "/api/topology",
            new SaveTopologyRequest([], [new TopologyEdge("e-bad", "", "sim-router-1")]),
            JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, badEdgeResponse.StatusCode);
    }

    [Fact]
    public async Task TopologyRepository_DeserializesLegacyJsonWithDefaults()
    {
        var connString = $"Data Source=broadcast_topo_legacy_{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        await using var keepAlive = new SqliteConnection(connString);
        await keepAlive.OpenAsync();

        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(options => options.UseSqlite(connString));
        services.AddScoped<ITopologyRepository, SqliteTopologyRepository>();
        await using var provider = services.BuildServiceProvider();

        var updatedAt = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);
        await using (var scope = provider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.EnsureCreatedAsync();

            db.TopologyLayouts.Add(new TopologyLayoutEntity
            {
                Id = TopologyLayoutEntity.DefaultId,
                LayoutJson = """{"nodes":[{"deviceId":"d1","x":1,"y":2}],"edges":[{"id":"e1","sourceDeviceId":"d1","targetDeviceId":"d2","label":"SDI"}]}""",
                UpdatedAt = updatedAt
            });
            await db.SaveChangesAsync();
        }

        await using (var scope = provider.CreateAsyncScope())
        {
            var repo = scope.ServiceProvider.GetRequiredService<ITopologyRepository>();
            var layout = await repo.GetAsync();

            Assert.Equal("default", layout.Id);
            Assert.Equal("Default", layout.Name);
            Assert.Single(layout.Nodes);
            Assert.Equal("d1", layout.Nodes[0].DeviceId);
            Assert.Equal(TopologyNodeKind.Device, layout.Nodes[0].Kind);
            Assert.Single(layout.Edges);
            Assert.Equal(SignalType.Generic, layout.Edges[0].SignalType);
            Assert.Null(layout.Edges[0].SourcePortIndex);
            Assert.Null(layout.Edges[0].TargetPortIndex);
        }
    }

    [Fact]
    public async Task TopologiesMultiViewEndpoints_CrudValidationAndSignalR_WorkEndToEnd()
    {
        await using var factory = new BroadcastApiFactory(enableSimulation: true);
        await factory.InitializeAsync();
        using var client = factory.CreateClient();

        // Connect SignalR client over LongPolling with TestServer handler.
        var receivedNotifications = new List<TopologyUpdatedNotification>();
        var tcs = new TaskCompletionSource<TopologyUpdatedNotification>(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var hubConnection = new HubConnectionBuilder()
            .WithUrl(new Uri(client.BaseAddress!, "/hubs/monitoring"), options =>
            {
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
            })
            .Build();

        hubConnection.On<TopologyUpdatedNotification>(MonitoringHubEvents.TopologyUpdated, notification =>
        {
            lock (receivedNotifications)
            {
                receivedNotifications.Add(notification);
            }
            if (notification.TopologyId == "studio-a" && !notification.Deleted)
            {
                tcs.TrySetResult(notification);
            }
        });

        await hubConnection.StartAsync();

        // List always includes "default".
        var initialList = await client.GetFromJsonAsync<List<TopologySummary>>("/api/topologies", JsonOptions);
        Assert.NotNull(initialList);
        Assert.Contains(initialList!, s => s.Id == "default");

        // Invalid slug -> 400.
        var badSlug = await client.PutAsJsonAsync(
            "/api/topologies/bad%20slug!",
            new SaveTopologyRequest([], [], "Bad"),
            JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, badSlug.StatusCode);

        // Negative port index -> 400.
        var badPort = await client.PutAsJsonAsync(
            "/api/topologies/studio-a",
            new SaveTopologyRequest(
                [new TopologyNodePosition("n1", 0, 0)],
                [new TopologyEdge("e1", "n1", "n1", "Bad", SignalType.Sdi, SourcePortIndex: -1)],
                "Studio A"),
            JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, badPort.StatusCode);

        // Valid PUT creates "studio-a" and broadcasts TopologyUpdated.
        var createReq = new SaveTopologyRequest(
            Nodes:
            [
                new TopologyNodePosition("cam-1", 10, 20, TopologyNodeKind.VirtualSource, "CAM 1"),
                new TopologyNodePosition("sim-router-1", 280, 20, TopologyNodeKind.Device, "Main Router")
            ],
            Edges:
            [
                new TopologyEdge("e-cam1", "cam-1", "sim-router-1", "CAM 1", SignalType.Sdi, SourcePortIndex: 0, TargetPortIndex: 1, Level: "Video")
            ],
            Name: "Studio A MCR",
            Description: "Primary production flow");

        var putRes = await client.PutAsJsonAsync("/api/topologies/studio-a", createReq, JsonOptions);
        Assert.Equal(HttpStatusCode.OK, putRes.StatusCode);

        var notification = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("studio-a", notification.TopologyId);
        Assert.Equal("Studio A MCR", notification.Name);
        Assert.False(notification.Deleted);

        var fetched = await client.GetFromJsonAsync<TopologyLayout>("/api/topologies/studio-a", JsonOptions);
        Assert.NotNull(fetched);
        Assert.Equal("Studio A MCR", fetched!.Name);
        Assert.Equal(TopologyNodeKind.VirtualSource, fetched.Nodes.First(n => n.DeviceId == "cam-1").Kind);
        Assert.Equal(SignalType.Sdi, fetched.Edges[0].SignalType);
        Assert.Equal(1, fetched.Edges[0].TargetPortIndex);

        // Live-state endpoint aggregates simulator state.
        var liveState = await client.GetFromJsonAsync<TopologyLiveStateDto>("/api/topology/live-state", JsonOptions);
        Assert.NotNull(liveState);
        Assert.NotNull(liveState!.PortsByDevice);
        Assert.NotNull(liveState.CrosspointsByDevice);
        Assert.NotNull(liveState.TalliesByDevice);
        Assert.NotNull(liveState.ParametersByDevice);

        // Cannot delete "default".
        var deleteDefaultRes = await client.DeleteAsync("/api/topologies/default");
        Assert.Equal(HttpStatusCode.BadRequest, deleteDefaultRes.StatusCode);

        // Delete "studio-a" succeeds and returns 404 on subsequent GET.
        var deleteRes = await client.DeleteAsync("/api/topologies/studio-a");
        Assert.Equal(HttpStatusCode.NoContent, deleteRes.StatusCode);

        var afterDelete = await client.GetAsync("/api/topologies/studio-a");
        Assert.Equal(HttpStatusCode.NotFound, afterDelete.StatusCode);
    }

    [Fact]
    public async Task TopologyMultiViewEndpoints_EnforceRbacWhenAuthEnabled()
    {
        await using var factory = new AuthEnabledApiFactory();
        await factory.InitializeAsync();
        using var client = factory.CreateClient();

        // Login as Viewer and Admin.
        var viewerLogin = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("viewer", "viewer-pass"), JsonOptions);
        Assert.Equal(HttpStatusCode.OK, viewerLogin.StatusCode);
        var viewerToken = (await viewerLogin.Content.ReadFromJsonAsync<LoginResponse>(JsonOptions))!.Token;

        var adminLogin = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("admin", "admin-pass"), JsonOptions);
        Assert.Equal(HttpStatusCode.OK, adminLogin.StatusCode);
        var adminToken = (await adminLogin.Content.ReadFromJsonAsync<LoginResponse>(JsonOptions))!.Token;

        // Viewer can GET list and live-state.
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", viewerToken);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/topologies")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/topology/live-state")).StatusCode);

        // Viewer cannot PUT or DELETE.
        var viewerPut = await client.PutAsJsonAsync(
            "/api/topologies/rbac-view",
            new SaveTopologyRequest([], [], "RBAC View"),
            JsonOptions);
        Assert.Equal(HttpStatusCode.Forbidden, viewerPut.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.DeleteAsync("/api/topologies/rbac-view")).StatusCode);

        // Admin can PUT and DELETE.
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var adminPut = await client.PutAsJsonAsync(
            "/api/topologies/rbac-view",
            new SaveTopologyRequest([], [], "RBAC View"),
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, adminPut.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync("/api/topologies/rbac-view")).StatusCode);
    }

    [Fact]
    public async Task TopologyLiveStateEndpoint_IncludesRouterConfigsByDevice_ForVideohubDrivers()
    {
        await using var factory = new BroadcastApiFactory(enableSimulation: true);
        await factory.InitializeAsync();
        using var client = factory.CreateClient();

        var registry = factory.Services.GetRequiredService<IDeviceRegistry>();
        var eventBus = factory.Services.GetRequiredService<IEventBus>();

        await using var transport = new FakeTransport();
        var vhDevice = new Device("vh-live-topo", "Videohub Live", "VideoRouter", "Videohub", "127.0.0.1:9990");
        await using var vhDriver = new VideohubDriver(vhDevice, transport, eventBus);
        await vhDriver.StartAsync();
        registry.Register(vhDriver);

        transport.EnqueueIncoming(Encoding.UTF8.GetBytes(
            "PROTOCOL PREAMBLE:\nVersion: 2.8\n\n" +
            "VIDEOHUB DEVICE:\nModel name: Blackmagic Videohub 40x40 12G\nVideo inputs: 2\nVideo outputs: 2\nSerial ports: 1\n\n" +
            "CONFIGURATION:\nTake Mode: true\n\n" +
            "SERIAL PORT DIRECTIONS:\n0 control\n\n" +
            "VIDEO INPUT STATUS:\n0 BNC\n1 Optical\n\n" +
            "VIDEO OUTPUT LOCKS:\n0 O\n1 L\n\n" +
            "END PRELUDE:\n\n"));

        var deadline = DateTimeOffset.UtcNow.AddSeconds(3);
        while (DateTimeOffset.UtcNow < deadline && !(await vhDriver.GetConfigurationAsync()).InitialDumpCompleted)
        {
            await Task.Delay(15);
        }

        var live = await client.GetFromJsonAsync<TopologyLiveStateDto>("/api/topology/live-state", JsonOptions);
        Assert.NotNull(live);
        Assert.NotNull(live!.RouterConfigsByDevice);
        Assert.True(live.RouterConfigsByDevice!.TryGetValue("vh-live-topo", out var cfg));
        Assert.Equal("Blackmagic Videohub 40x40 12G", cfg.ModelName);
        Assert.True(cfg.TakeMode);
        Assert.Equal(SerialPortDirection.Control, cfg.SerialPortDirections[0]);
        Assert.Equal(PortHardwareStatus.Bnc, cfg.VideoInputStatuses[0]);
        Assert.Equal(PortHardwareStatus.Optical, cfg.VideoInputStatuses[1]);
        Assert.Equal(RouterLockOwnership.Owned, cfg.VideoOutputLocks[0]);
        Assert.Equal(RouterLockOwnership.LockedByOther, cfg.VideoOutputLocks[1]);

        // Simulated drivers without IRouterConfigurationControl stay healthy in the snapshot.
        Assert.True(live.ParametersByDevice.ContainsKey("sim-server-1"));
        Assert.True(live.PortsByDevice.ContainsKey("sim-router-1"));
    }
}
