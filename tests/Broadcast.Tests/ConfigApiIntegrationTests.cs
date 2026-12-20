using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Broadcast.Api.Models;
using Broadcast.Core;
using Broadcast.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Broadcast.Tests;

public sealed class ConfigApiIntegrationTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task ConfigProfilesAndDriversEndpoints_ListAvailableProfilesAndDrivers()
    {
        await using var factory = new BroadcastApiFactory();
        await factory.InitializeAsync();
        using var client = factory.CreateClient();

        var profiles = await client.GetFromJsonAsync<List<SnmpProfileSummaryDto>>("/api/config/profiles", JsonOptions);
        Assert.NotNull(profiles);
        Assert.Contains(profiles!, p => p.FileName == "generic-mib2.json" && p.ProfileId == "generic-mib2");
        Assert.Contains(profiles!, p => p.FileName == "windows-lhm.json" && p.ProfileId == "windows-lhm");

        var drivers = await client.GetFromJsonAsync<List<string>>("/api/config/drivers", JsonOptions);
        Assert.NotNull(drivers);
        Assert.Contains("Videohub", drivers!);
        Assert.Contains("SnmpGeneric", drivers!);
        Assert.Contains("SimulatedRouter", drivers!);
        Assert.Contains("SimulatedTelemetry", drivers!);
    }

    [Fact]
    public async Task ConfigDevicesCrud_HotAppliesCreateUpdateDisableAndDelete()
    {
        await using var factory = new BroadcastApiFactory();
        await factory.InitializeAsync();
        using var client = factory.CreateClient();

        // Create enabled simulated router config -> starts immediately in memory.
        var createReq = new DeviceConfigurationRequest(
            Id: "cfg-sim-1",
            Name: "Hot Router",
            DriverType: "SimulatedRouter",
            Host: "simulated",
            Port: 0,
            Enabled: true,
            ProfilePath: null,
            SettingsJson: "{\"zone\":\"A\"}");

        var createResp = await client.PostAsJsonAsync("/api/config/devices", createReq, JsonOptions);
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);

        var configs = await client.GetFromJsonAsync<List<DeviceConfiguration>>("/api/config/devices", JsonOptions);
        Assert.NotNull(configs);
        Assert.Contains(configs!, c => c.Id == "cfg-sim-1" && c.Enabled);

        // Wait for live driver to transition to Connected.
        DeviceSummaryDto? live = null;
        var deadline = DateTimeOffset.UtcNow.AddSeconds(3);
        while (DateTimeOffset.UtcNow < deadline)
        {
            var resp = await client.GetAsync("/api/devices/cfg-sim-1");
            if (resp.IsSuccessStatusCode)
            {
                live = await resp.Content.ReadFromJsonAsync<DeviceSummaryDto>(JsonOptions);
                if (live?.ConnectionState == ConnectionState.Connected && live.Capabilities.Contains("RouterControl"))
                {
                    break;
                }
            }
            await Task.Delay(25);
        }

        Assert.NotNull(live);
        Assert.Equal(ConnectionState.Connected, live!.ConnectionState);
        Assert.Contains("RouterControl", live.Capabilities);

        // Update to disable -> driver stops and unregisters in hot reload.
        var disableReq = createReq with { Name = "Hot Router Disabled", Enabled = false };
        var updateResp = await client.PutAsJsonAsync("/api/config/devices/cfg-sim-1", disableReq, JsonOptions);
        Assert.Equal(HttpStatusCode.OK, updateResp.StatusCode);

        var afterDisable = await client.GetFromJsonAsync<DeviceSummaryDto>("/api/devices/cfg-sim-1", JsonOptions);
        Assert.NotNull(afterDisable);
        Assert.Empty(afterDisable!.Capabilities);
        Assert.Equal(ConnectionState.Disconnected, afterDisable.ConnectionState);

        // Delete config -> removed from both config and devices.
        var deleteResp = await client.DeleteAsync("/api/config/devices/cfg-sim-1");
        Assert.Equal(HttpStatusCode.NoContent, deleteResp.StatusCode);

        var notFound = await client.GetAsync("/api/devices/cfg-sim-1");
        Assert.Equal(HttpStatusCode.NotFound, notFound.StatusCode);

        var emptyConfigs = await client.GetFromJsonAsync<List<DeviceConfiguration>>("/api/config/devices", JsonOptions);
        Assert.Empty(emptyConfigs!);
    }

    [Fact]
    public async Task ConfigDevicesPost_RejectsInvalidDriverOrProfile()
    {
        await using var factory = new BroadcastApiFactory();
        await factory.InitializeAsync();
        using var client = factory.CreateClient();

        var badDriver = new DeviceConfigurationRequest("bad-1", "Bad", "UnknownDriver", "127.0.0.1", 1000, true);
        var resp1 = await client.PostAsJsonAsync("/api/config/devices", badDriver, JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, resp1.StatusCode);

        var badProfile = new DeviceConfigurationRequest("bad-2", "Bad SNMP", "SnmpGeneric", "127.0.0.1", 161, true, ProfilePath: "../evil.json");
        var resp2 = await client.PostAsJsonAsync("/api/config/devices", badProfile, JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, resp2.StatusCode);
    }

    [Fact]
    public async Task DeviceManagerService_AutoStartsEnabledDevicesFromSqliteOnBoot()
    {
        await using var factory = new BroadcastApiFactory();
        await factory.InitializeAsync();

        // Seed DeviceConfigurations BEFORE creating the client (before host startup).
        var dbOptions = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(factory.ConnectionString)
            .Options;

        await using (var seedDb = new AppDbContext(dbOptions))
        {
            await seedDb.Database.EnsureCreatedAsync();
            var repo = new SqliteDeviceConfigurationRepository(seedDb);
            await repo.UpsertAsync(new DeviceConfiguration(
                Id: "boot-router-1",
                Name: "Boot Auto Router",
                DriverType: "SimulatedRouter",
                Host: "simulated",
                Port: 0,
                Enabled: true));
            await repo.UpsertAsync(new DeviceConfiguration(
                Id: "boot-disabled-1",
                Name: "Boot Disabled",
                DriverType: "SimulatedTelemetry",
                Host: "simulated",
                Port: 0,
                Enabled: false));
        }

        using var client = factory.CreateClient();

        DeviceSummaryDto? autoStarted = null;
        var deadline = DateTimeOffset.UtcNow.AddSeconds(3);
        while (DateTimeOffset.UtcNow < deadline)
        {
            var resp = await client.GetAsync("/api/devices/boot-router-1");
            if (resp.IsSuccessStatusCode)
            {
                autoStarted = await resp.Content.ReadFromJsonAsync<DeviceSummaryDto>(JsonOptions);
                if (autoStarted?.ConnectionState == ConnectionState.Connected)
                {
                    break;
                }
            }
            await Task.Delay(25);
        }

        Assert.NotNull(autoStarted);
        Assert.Equal("Boot Auto Router", autoStarted!.Name);
        Assert.Equal(ConnectionState.Connected, autoStarted.ConnectionState);
        Assert.Contains("RouterControl", autoStarted.Capabilities);

        var disabledResp = await client.GetAsync("/api/devices/boot-disabled-1");
        Assert.Equal(HttpStatusCode.NotFound, disabledResp.StatusCode);
    }
}
