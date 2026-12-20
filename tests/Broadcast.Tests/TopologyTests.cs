using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Broadcast.Api.Models;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;
using Broadcast.Infrastructure.Persistence;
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
}
