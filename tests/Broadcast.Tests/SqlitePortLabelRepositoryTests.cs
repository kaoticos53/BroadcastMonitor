using Broadcast.Core;
using Broadcast.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Broadcast.Tests;

public sealed class SqlitePortLabelRepositoryTests
{
    [Fact]
    public async Task UpsertQueryUpdateAndDelete_PersistsInSqlite()
    {
        var connStr = $"Data Source=port_labels_{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        await using var keepAlive = new SqliteConnection(connStr);
        await keepAlive.OpenAsync();

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connStr)
            .Options;

        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var repo = new SqlitePortLabelRepository(db);
        var now = DateTimeOffset.UtcNow;

        await repo.UpsertAsync(new PortLabelConfig("dev-a", RouterPortDirection.Output, "Video", 0, "CAM 1", PortLabelMode.Fixed, now));
        await repo.UpsertAsync(new PortLabelConfig("dev-a", RouterPortDirection.Input, "Video", 1, null, PortLabelMode.FollowUpstream, now));
        await repo.UpsertAsync(new PortLabelConfig("dev-b", RouterPortDirection.Output, "Video", 2, "PGM", PortLabelMode.Fixed, now));

        var all = await repo.GetAllAsync();
        Assert.Equal(3, all.Count);

        var devA = await repo.GetByDeviceAsync("dev-a");
        Assert.Equal(2, devA.Count);
        Assert.Contains(devA, p => p.Direction == RouterPortDirection.Output && p.PortIndex == 0 && p.FixedLabel == "CAM 1" && p.Mode == PortLabelMode.Fixed);
        Assert.Contains(devA, p => p.Direction == RouterPortDirection.Input && p.PortIndex == 1 && p.FixedLabel is null && p.Mode == PortLabelMode.FollowUpstream);

        // Update existing entry.
        await repo.UpsertAsync(new PortLabelConfig("dev-a", RouterPortDirection.Output, "video", 0, "CAM UHD 1", PortLabelMode.FollowUpstream, now.AddSeconds(5)));
        devA = await repo.GetByDeviceAsync("dev-a");
        Assert.Equal(2, devA.Count);
        var updated = devA.Single(p => p.Direction == RouterPortDirection.Output && p.PortIndex == 0);
        Assert.Equal("CAM UHD 1", updated.FixedLabel);
        Assert.Equal(PortLabelMode.FollowUpstream, updated.Mode);

        // Delete existing returns true, deleting again returns false.
        Assert.True(await repo.DeleteAsync("dev-a", RouterPortDirection.Output, "Video", 0));
        Assert.False(await repo.DeleteAsync("dev-a", RouterPortDirection.Output, "Video", 0));
        Assert.Single(await repo.GetByDeviceAsync("dev-a"));
    }
}
