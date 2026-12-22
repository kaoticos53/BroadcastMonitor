using System.Text.Json;
using System.Text.Json.Serialization;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;
using Microsoft.EntityFrameworkCore;

namespace Broadcast.Infrastructure.Persistence;

public sealed class SqliteRouterSnapshotRepository(AppDbContext dbContext) : IRouterSnapshotRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public async Task<IReadOnlyList<RouterSnapshot>> GetByDeviceAsync(
        string deviceId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);

        var entities = await dbContext.RouterSnapshots
            .AsNoTracking()
            .Where(s => s.DeviceId == deviceId)
            .OrderByDescending(s => s.CapturedAt)
            .ThenBy(s => s.Name)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return entities.Select(ToDomain).ToArray();
    }

    public async Task<RouterSnapshot?> GetByIdAsync(string snapshotId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(snapshotId);

        var entity = await dbContext.RouterSnapshots
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == snapshotId, cancellationToken)
            .ConfigureAwait(false);

        return entity is null ? null : ToDomain(entity);
    }

    public async Task<RouterSnapshot> UpsertAsync(RouterSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentException.ThrowIfNullOrWhiteSpace(snapshot.Id);
        ArgumentException.ThrowIfNullOrWhiteSpace(snapshot.DeviceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(snapshot.Name);

        var portsJson = JsonSerializer.Serialize(snapshot.Ports ?? [], JsonOptions);
        var xptsJson = JsonSerializer.Serialize(snapshot.Crosspoints ?? [], JsonOptions);
        var cfgJson = snapshot.Configuration is null
            ? null
            : JsonSerializer.Serialize(snapshot.Configuration, JsonOptions);

        var existing = await dbContext.RouterSnapshots
            .FirstOrDefaultAsync(s => s.Id == snapshot.Id, cancellationToken)
            .ConfigureAwait(false);

        if (existing is null)
        {
            existing = new RouterSnapshotEntity
            {
                Id = snapshot.Id,
                DeviceId = snapshot.DeviceId,
                Name = snapshot.Name,
                Description = snapshot.Description,
                PortsJson = portsJson,
                CrosspointsJson = xptsJson,
                ConfigurationJson = cfgJson,
                CapturedAt = snapshot.CapturedAt
            };
            await dbContext.RouterSnapshots.AddAsync(existing, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            existing.Name = snapshot.Name;
            existing.Description = snapshot.Description;
            existing.PortsJson = portsJson;
            existing.CrosspointsJson = xptsJson;
            existing.ConfigurationJson = cfgJson;
            existing.CapturedAt = snapshot.CapturedAt;
        }

        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return ToDomain(existing);
    }

    public async Task<bool> DeleteAsync(string snapshotId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(snapshotId);

        var existing = await dbContext.RouterSnapshots
            .FirstOrDefaultAsync(s => s.Id == snapshotId, cancellationToken)
            .ConfigureAwait(false);

        if (existing is null)
        {
            return false;
        }

        dbContext.RouterSnapshots.Remove(existing);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    private static RouterSnapshot ToDomain(RouterSnapshotEntity entity)
    {
        var ports = JsonSerializer.Deserialize<List<RouterPort>>(entity.PortsJson, JsonOptions) ?? [];
        var xpts = JsonSerializer.Deserialize<List<Crosspoint>>(entity.CrosspointsJson, JsonOptions) ?? [];
        var cfg = string.IsNullOrWhiteSpace(entity.ConfigurationJson)
            ? null
            : JsonSerializer.Deserialize<RouterConfigurationSnapshot>(entity.ConfigurationJson, JsonOptions);

        return new RouterSnapshot(
            Id: entity.Id,
            DeviceId: entity.DeviceId,
            Name: entity.Name,
            Description: entity.Description,
            CapturedAt: entity.CapturedAt,
            Ports: ports,
            Crosspoints: xpts,
            Configuration: cfg);
    }
}
