using Broadcast.Contracts.Persistence;
using Broadcast.Core;
using Microsoft.EntityFrameworkCore;

namespace Broadcast.Infrastructure.Persistence;

public sealed class SqliteDeviceConfigurationRepository(AppDbContext dbContext) : IDeviceConfigurationRepository
{
    public async Task<IReadOnlyList<DeviceConfiguration>> GetAllAsync(
        bool? enabledOnly = null,
        CancellationToken cancellationToken = default)
    {
        IQueryable<DeviceConfigurationEntity> query = dbContext.DeviceConfigurations.AsNoTracking();

        if (enabledOnly == true)
        {
            query = query.Where(c => c.Enabled);
        }

        var entities = await query
            .OrderBy(c => c.Name)
            .ThenBy(c => c.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return entities.Select(e => e.ToDomain()).ToArray();
    }

    public async Task<DeviceConfiguration?> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        var entity = await dbContext.DeviceConfigurations
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == id, cancellationToken)
            .ConfigureAwait(false);

        return entity?.ToDomain();
    }

    public async Task UpsertAsync(DeviceConfiguration configuration, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var existing = await dbContext.DeviceConfigurations
            .FirstOrDefaultAsync(c => c.Id == configuration.Id, cancellationToken)
            .ConfigureAwait(false);

        if (existing is null)
        {
            await dbContext.DeviceConfigurations
                .AddAsync(DeviceConfigurationEntity.FromDomain(configuration), cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            existing.UpdateFromDomain(configuration);
        }

        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        var existing = await dbContext.DeviceConfigurations
            .FirstOrDefaultAsync(c => c.Id == id, cancellationToken)
            .ConfigureAwait(false);

        if (existing is null)
        {
            return false;
        }

        dbContext.DeviceConfigurations.Remove(existing);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }
}
