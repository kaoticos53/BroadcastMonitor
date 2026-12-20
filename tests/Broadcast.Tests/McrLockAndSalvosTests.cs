using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Broadcast.Api.Models;
using Broadcast.Contracts;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;
using Broadcast.Drivers.Nmos;
using Broadcast.Drivers.Simulation;
using Broadcast.Drivers.Swp08;
using Broadcast.Drivers.Videohub;
using Broadcast.Infrastructure.Messaging;
using Broadcast.Infrastructure.Persistence;
using Broadcast.Tests.Fakes;
using Broadcast.Transports;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Broadcast.Tests;

public sealed class McrLockAndSalvosTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task VideohubDriver_SetOutputLockAsync_SendsLockAndUnlockCommands_AndRespectsIsp()
    {
        using var eventBus = new InMemoryEventBus();
        await using var transport = new FakeTransport();
        var sentCommands = new List<string>();

        transport.OnSendAsync = (bytes, _) =>
        {
            var text = Encoding.UTF8.GetString(bytes);
            sentCommands.Add(text);
            if (text.Contains("VIDEO OUTPUT LOCKS:\n1 O\n\n", StringComparison.Ordinal))
            {
                transport.EnqueueIncoming(Encoding.UTF8.GetBytes("VIDEO OUTPUT LOCKS:\n1 O\n\nACK\n\n"));
            }
            else if (text.Contains("VIDEO OUTPUT LOCKS:\n1 U\n\n", StringComparison.Ordinal))
            {
                transport.EnqueueIncoming(Encoding.UTF8.GetBytes("VIDEO OUTPUT LOCKS:\n1 U\n\nACK\n\n"));
            }
            else if (text.Contains("VIDEO OUTPUT LOCKS:\n1 F\n\n", StringComparison.Ordinal))
            {
                transport.EnqueueIncoming(Encoding.UTF8.GetBytes("VIDEO OUTPUT LOCKS:\n1 F\n\nACK\n\n"));
            }

            return Task.CompletedTask;
        };

        var device = new Device("vh-lock-1", "VH Lock", "VideoRouter", "Videohub", "127.0.0.1:9990");
        await using var driver = new VideohubDriver(device, transport, eventBus);
        await driver.StartAsync();

        transport.EnqueueIncoming(Encoding.UTF8.GetBytes(
            "VIDEOHUB DEVICE:\nVideo inputs: 2\nVideo outputs: 2\n\n" +
            "VIDEO OUTPUT ROUTING:\n0 0\n1 1\n\n" +
            "VIDEO OUTPUT LOCKS:\n0 U\n1 U\n\n"));

        var deadline = DateTimeOffset.UtcNow.AddSeconds(3);
        while (DateTimeOffset.UtcNow < deadline && (await driver.GetCrosspointsAsync()).Count < 2)
        {
            await Task.Delay(15);
        }

        IDeviceDriver vhAsBase = driver;
        var lockControl = Assert.IsAssignableFrom<IRouterLockControl>(vhAsBase);

        var locked = await lockControl.SetOutputLockAsync(destinationIndex: 1, isLocked: true);
        Assert.True(locked.IsLocked);
        Assert.Contains(sentCommands, c => c.Contains("1 O", StringComparison.Ordinal));

        var unlocked = await lockControl.SetOutputLockAsync(destinationIndex: 1, isLocked: false);
        Assert.False(unlocked.IsLocked);
        Assert.Contains(sentCommands, c => c.Contains("1 U", StringComparison.Ordinal));

        await lockControl.SetOutputLockAsync(destinationIndex: 1, isLocked: false, forceUnlock: true);
        Assert.Contains(sentCommands, c => c.Contains("1 F", StringComparison.Ordinal));

        // Negative ISP assertions: Swp08Driver and NmosRouterDriver do NOT implement IRouterLockControl.
        await using var swpTransport = new FakeTransport();
        await using var swpDriver = new Swp08Driver(new Device("swp-1", "SWP", "VideoRouter", "Swp08", "127.0.0.1:8910"), swpTransport, eventBus);
        IDeviceDriver swpAsBase = swpDriver;
        Assert.False(swpAsBase is IRouterLockControl);

        await using var httpTransport = new HttpRestTransport(new HttpRestTransportOptions(new Uri("http://127.0.0.1:8080")));
        await using var nmosDriver = new NmosRouterDriver(new Device("nmos-1", "NMOS", "VideoRouter", "Nmos", "127.0.0.1:8080"), httpTransport, eventBus);
        IDeviceDriver nmosAsBase = nmosDriver;
        Assert.False(nmosAsBase is IRouterLockControl);
    }

    [Fact]
    public async Task SimulatedRouterDriver_SetOutputLockAsync_UnlocksAndRelocksAux6()
    {
        using var eventBus = new InMemoryEventBus();
        var device = new Device("sim-lock-1", "Sim Router", "VideoRouter", "Simulated", "sim:0");
        await using var driver = new SimulatedRouterDriver(device, eventBus);
        await driver.StartAsync();

        var lockControl = Assert.IsAssignableFrom<IRouterLockControl>((IDeviceDriver)driver);

        // AUX 6 (index 7) starts locked.
        await Assert.ThrowsAsync<InvalidOperationException>(() => driver.RouteAsync(7, 2));

        var unlocked = await lockControl.SetOutputLockAsync(7, isLocked: false);
        Assert.False(unlocked.IsLocked);

        var routed = await driver.RouteAsync(7, 2);
        Assert.Equal(2, routed.SourceIndex);

        var relocked = await lockControl.SetOutputLockAsync(7, isLocked: true);
        Assert.True(relocked.IsLocked);
        await Assert.ThrowsAsync<InvalidOperationException>(() => driver.RouteAsync(7, 3));
    }

    [Fact]
    public async Task SqliteSalvoRepository_CrudRoundtrip_InMemorySqlite()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();

        ISalvoRepository repo = new SqliteSalvoRepository(db);

        var salvo = new RoutingSalvo(
            Id: "salvo-news",
            Name: "News Open",
            Description: "Main news rundown preset",
            Entries:
            [
                new SalvoEntry("sim-router-1", 0, 1, "Video"),
                new SalvoEntry("sim-router-1", 1, 2, "Video")
            ]);

        var created = await repo.UpsertAsync(salvo);
        Assert.Equal("salvo-news", created.Id);
        Assert.Equal(2, created.Entries.Count);

        var all = await repo.GetAllAsync();
        Assert.Single(all);
        Assert.Equal("News Open", all[0].Name);

        var updated = await repo.UpsertAsync(salvo with { Name = "News Open v2" });
        Assert.Equal("News Open v2", updated.Name);

        var fetched = await repo.GetByIdAsync("salvo-news");
        Assert.NotNull(fetched);
        Assert.Equal("News Open v2", fetched!.Name);

        Assert.True(await repo.DeleteAsync("salvo-news"));
        Assert.False(await repo.DeleteAsync("salvo-news"));
        Assert.Null(await repo.GetByIdAsync("salvo-news"));
    }

    [Fact]
    public async Task Api_LockUnlockAndSalvosEndpoints_WorkEndToEnd_IncludingPartialFailure()
    {
        await using var factory = new BroadcastApiFactory(enableSimulation: true);
        await factory.InitializeAsync();
        using var client = factory.CreateClient();

        // Wait for simulated devices.
        var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (DateTimeOffset.UtcNow < deadline)
        {
            var devices = await client.GetFromJsonAsync<List<DeviceSummaryDto>>("/api/devices", JsonOptions);
            if (devices is not null && devices.Any(d => d.Id == "sim-router-1" && d.ConnectionState == ConnectionState.Connected))
            {
                break;
            }
            await Task.Delay(25);
        }

        // Lock/unlock on non-lock device returns 400.
        var nonLock = await client.PostAsJsonAsync(
            "/api/devices/sim-server-1/outputs/0/lock",
            new SetOutputLockRequest(),
            JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, nonLock.StatusCode);

        // Lock/unlock on unknown device returns 404.
        var missingLock = await client.PostAsJsonAsync(
            "/api/devices/no-such-device/outputs/0/lock",
            new SetOutputLockRequest(),
            JsonOptions);
        Assert.Equal(HttpStatusCode.NotFound, missingLock.StatusCode);

        // Create salvo referencing unlocked dest 0 and locked AUX 6 (dest 7).
        var createSalvo = await client.PostAsJsonAsync(
            "/api/salvos",
            new UpsertSalvoRequest(
                Id: "salvo-mcr-1",
                Name: "MCR Switch",
                Description: "Routes PGM and AUX 6",
                Entries:
                [
                    new SalvoEntry("sim-router-1", 0, 4, "Video"),
                    new SalvoEntry("sim-router-1", 7, 2, "Video")
                ]),
            JsonOptions);
        Assert.Equal(HttpStatusCode.Created, createSalvo.StatusCode);

        // Execute while dest 7 is locked -> partial failure (1 succeeded, 1 failed).
        var partialExec = await client.PostAsync("/api/salvos/salvo-mcr-1/execute", null);
        Assert.Equal(HttpStatusCode.OK, partialExec.StatusCode);
        var partialResult = await partialExec.Content.ReadFromJsonAsync<SalvoExecutionResult>(JsonOptions);
        Assert.NotNull(partialResult);
        Assert.False(partialResult!.AllSucceeded);
        Assert.Equal(1, partialResult.SucceededCount);
        Assert.Equal(1, partialResult.FailedCount);
        Assert.True(partialResult.Results[0].Succeeded);
        Assert.False(partialResult.Results[1].Succeeded);

        // Unlock AUX 6 (dest 7) -> 200 OK.
        var unlockResp = await client.PostAsJsonAsync(
            "/api/devices/sim-router-1/outputs/7/unlock",
            new SetOutputLockRequest("Video"),
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, unlockResp.StatusCode);
        var unlocked = await unlockResp.Content.ReadFromJsonAsync<Crosspoint>(JsonOptions);
        Assert.NotNull(unlocked);
        Assert.False(unlocked!.IsLocked);

        // Execute again -> all succeeded!
        var fullExec = await client.PostAsync("/api/salvos/salvo-mcr-1/execute", null);
        Assert.Equal(HttpStatusCode.OK, fullExec.StatusCode);
        var fullResult = await fullExec.Content.ReadFromJsonAsync<SalvoExecutionResult>(JsonOptions);
        Assert.NotNull(fullResult);
        Assert.True(fullResult!.AllSucceeded);
        Assert.Equal(2, fullResult.SucceededCount);
        Assert.Equal(0, fullResult.FailedCount);

        // Relock dest 7 -> 200 OK.
        var relockResp = await client.PostAsJsonAsync(
            "/api/devices/sim-router-1/outputs/7/lock",
            new SetOutputLockRequest("Video"),
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, relockResp.StatusCode);
        var relocked = await relockResp.Content.ReadFromJsonAsync<Crosspoint>(JsonOptions);
        Assert.True(relocked!.IsLocked);

        // Delete salvo.
        var delResp = await client.DeleteAsync("/api/salvos/salvo-mcr-1");
        Assert.Equal(HttpStatusCode.NoContent, delResp.StatusCode);
    }
}
