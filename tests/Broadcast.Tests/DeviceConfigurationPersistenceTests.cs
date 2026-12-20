using Broadcast.Core;
using Broadcast.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Broadcast.Tests;

public sealed class DeviceConfigurationPersistenceTests
{
    private static async Task<(SqliteConnection Connection, AppDbContext DbContext)> CreateInMemoryDbAsync()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        var dbContext = new AppDbContext(options);
        await dbContext.Database.EnsureCreatedAsync();
        return (connection, dbContext);
    }

    [Fact]
    public async Task DeviceConfigurationRepository_SupportsCrudAndEnabledFilter()
    {
        var (connection, dbContext) = await CreateInMemoryDbAsync();
        await using var _ = connection;
        await using var __ = dbContext;

        var repository = new SqliteDeviceConfigurationRepository(dbContext);

        var vhConfig = new DeviceConfiguration(
            Id: "vh-cfg-1",
            Name: "Studio Videohub",
            DriverType: "Videohub",
            Host: "10.0.0.10",
            Port: 9990,
            Enabled: true,
            ProfilePath: null,
            SettingsJson: "{\"matrixId\":\"A\"}");

        var snmpConfig = new DeviceConfiguration(
            Id: "snmp-cfg-1",
            Name: "Playout Server",
            DriverType: "SnmpGeneric",
            Host: "10.0.0.20",
            Port: 161,
            Enabled: false,
            ProfilePath: "windows-lhm.json",
            SettingsJson: "{\"community\":\"public\"}");

        await repository.UpsertAsync(vhConfig);
        await repository.UpsertAsync(snmpConfig);

        var loaded = await repository.GetByIdAsync("snmp-cfg-1");
        Assert.NotNull(loaded);
        Assert.Equal("windows-lhm.json", loaded!.ProfilePath);
        Assert.Equal("{\"community\":\"public\"}", loaded.SettingsJson);
        Assert.False(loaded.Enabled);

        var all = await repository.GetAllAsync();
        Assert.Equal(2, all.Count);

        var enabledOnly = await repository.GetAllAsync(enabledOnly: true);
        var single = Assert.Single(enabledOnly);
        Assert.Equal("vh-cfg-1", single.Id);

        // Update existing config.
        var updated = snmpConfig with { Name = "Playout MCR", Enabled = true };
        await repository.UpsertAsync(updated);

        var reloaded = await repository.GetByIdAsync("snmp-cfg-1");
        Assert.NotNull(reloaded);
        Assert.Equal("Playout MCR", reloaded!.Name);
        Assert.True(reloaded.Enabled);
        Assert.Equal(2, (await repository.GetAllAsync(enabledOnly: true)).Count);

        // Delete config.
        Assert.True(await repository.DeleteAsync("vh-cfg-1"));
        Assert.False(await repository.DeleteAsync("vh-cfg-1"));
        Assert.Null(await repository.GetByIdAsync("vh-cfg-1"));
    }
}
