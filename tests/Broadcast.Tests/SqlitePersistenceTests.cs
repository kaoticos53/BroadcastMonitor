using Broadcast.Core;
using Broadcast.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Broadcast.Tests;

public sealed class SqlitePersistenceTests
{
    private static async Task<(SqliteConnection Connection, BroadcastDbContext DbContext)> CreateInMemoryDbAsync()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<BroadcastDbContext>()
            .UseSqlite(connection)
            .Options;

        var dbContext = new BroadcastDbContext(options);
        await dbContext.Database.EnsureCreatedAsync();
        return (connection, dbContext);
    }

    [Fact]
    public async Task DeviceRepository_SupportsFullCrudAndMetadataRoundTrip()
    {
        var (connection, dbContext) = await CreateInMemoryDbAsync();
        await using var _ = connection;
        await using var __ = dbContext;

        var repository = new SqliteDeviceRepository(dbContext);

        var device = new Device(
            Id: "vh-1",
            Name: "Videohub Studio",
            DeviceType: "VideoRouter",
            Protocol: "Videohub",
            Endpoint: "10.0.0.10:9990",
            ConnectionState: ConnectionState.Disconnected,
            ProfileName: null,
            Metadata: new Dictionary<string, string> { ["rack"] = "A1", ["room"] = "MCR" });

        await repository.UpsertAsync(device);

        var loaded = await repository.GetByIdAsync("vh-1");
        Assert.NotNull(loaded);
        Assert.Equal("Videohub Studio", loaded!.Name);
        Assert.Equal(ConnectionState.Disconnected, loaded.ConnectionState);
        Assert.NotNull(loaded.Metadata);
        Assert.Equal("MCR", loaded.Metadata!["room"]);

        var updated = device with { Name = "Videohub MCR", ConnectionState = ConnectionState.Connected };
        await repository.UpsertAsync(updated);

        var all = await repository.GetAllAsync();
        var single = Assert.Single(all);
        Assert.Equal("Videohub MCR", single.Name);
        Assert.Equal(ConnectionState.Connected, single.ConnectionState);

        Assert.True(await repository.DeleteAsync("vh-1"));
        Assert.False(await repository.DeleteAsync("vh-1"));
        Assert.Null(await repository.GetByIdAsync("vh-1"));
    }

    [Fact]
    public async Task AlarmRepository_PersistsLifecycleAndFiltersCorrectly()
    {
        var (connection, dbContext) = await CreateInMemoryDbAsync();
        await using var _ = connection;
        await using var __ = dbContext;

        var repository = new SqliteAlarmRepository(dbContext);

        var t0 = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);
        var alarm1 = Alarm.Raise("alm-1", "dev-1", "FAN_FAIL", AlarmSeverity.Warning, "Fan slow", t0);
        var alarm2 = Alarm.Raise("alm-2", "dev-2", "PSU_FAIL", AlarmSeverity.Critical, "PSU lost", t0.AddMinutes(5));

        await repository.UpsertAsync(alarm1);
        await repository.UpsertAsync(alarm2);

        var acked1 = alarm1.Acknowledge("operator-1", t0.AddMinutes(2));
        await repository.UpsertAsync(acked1);

        var cleared1 = acked1.Clear(t0.AddMinutes(6));
        await repository.UpsertAsync(cleared1);

        var allOrdered = await repository.GetAllAsync();
        Assert.Equal(2, allOrdered.Count);
        Assert.Equal("alm-2", allOrdered[0].Id);
        Assert.Equal("alm-1", allOrdered[1].Id);

        var activeOnly = await repository.GetAllAsync(state: AlarmState.Active);
        Assert.Single(activeOnly);
        Assert.Equal("alm-2", activeOnly[0].Id);

        var dev1Cleared = await repository.GetAllAsync(deviceId: "dev-1", state: AlarmState.Cleared);
        var persisted = Assert.Single(dev1Cleared);
        Assert.Equal("operator-1", persisted.AckedBy);
        Assert.Equal(t0.AddMinutes(2), persisted.AckedAt);
        Assert.Equal(t0.AddMinutes(6), persisted.ClearedAt);
    }
}
