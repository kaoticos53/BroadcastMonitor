using Broadcast.Contracts.Persistence;
using Broadcast.Core;
using Microsoft.EntityFrameworkCore;

namespace Broadcast.Infrastructure.Persistence;

public sealed class SqliteDeviceRepository(BroadcastDbContext dbContext) : IDeviceRepository
{
    public async Task<IReadOnlyList<Device>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var entities = await dbContext.Devices
            .AsNoTracking()
            .OrderBy(d => d.Name)
            .ThenBy(d => d.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return entities.Select(e => e.ToDomain()).ToArray();
    }

    public async Task<Device?> GetByIdAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);

        var entity = await dbContext.Devices
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == deviceId, cancellationToken)
            .ConfigureAwait(false);

        return entity?.ToDomain();
    }

    public async Task UpsertAsync(Device device, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(device);

        var existing = await dbContext.Devices
            .FirstOrDefaultAsync(d => d.Id == device.Id, cancellationToken)
            .ConfigureAwait(false);

        if (existing is null)
        {
            await dbContext.Devices.AddAsync(DeviceEntity.FromDomain(device), cancellationToken).ConfigureAwait(false);
        }
        else
        {
            existing.UpdateFromDomain(device);
        }

        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> DeleteAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);

        var existing = await dbContext.Devices
            .FirstOrDefaultAsync(d => d.Id == deviceId, cancellationToken)
            .ConfigureAwait(false);

        if (existing is null)
        {
            return false;
        }

        dbContext.Devices.Remove(existing);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }
}
