using Broadcast.Contracts.Persistence;
using Broadcast.Core;
using Microsoft.EntityFrameworkCore;

namespace Broadcast.Infrastructure.Persistence;

public sealed class SqliteAlarmRepository(BroadcastDbContext dbContext) : IAlarmRepository
{
    public async Task<IReadOnlyList<Alarm>> GetAllAsync(
        string? deviceId = null,
        AlarmState? state = null,
        CancellationToken cancellationToken = default)
    {
        IQueryable<AlarmEntity> query = dbContext.Alarms.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(deviceId))
        {
            query = query.Where(a => a.DeviceId == deviceId);
        }

        if (state.HasValue)
        {
            query = query.Where(a => a.State == state.Value);
        }

        var entities = await query
            .OrderByDescending(a => a.RaisedAt)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return entities.Select(e => e.ToDomain()).ToArray();
    }

    public async Task<Alarm?> GetByIdAsync(string alarmId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(alarmId);

        var entity = await dbContext.Alarms
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == alarmId, cancellationToken)
            .ConfigureAwait(false);

        return entity?.ToDomain();
    }

    public async Task UpsertAsync(Alarm alarm, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(alarm);

        var existing = await dbContext.Alarms
            .FirstOrDefaultAsync(a => a.Id == alarm.Id, cancellationToken)
            .ConfigureAwait(false);

        if (existing is null)
        {
            await dbContext.Alarms.AddAsync(AlarmEntity.FromDomain(alarm), cancellationToken).ConfigureAwait(false);
        }
        else
        {
            existing.UpdateFromDomain(alarm);
        }

        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}
