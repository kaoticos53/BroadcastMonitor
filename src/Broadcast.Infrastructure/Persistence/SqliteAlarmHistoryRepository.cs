using Broadcast.Contracts.Persistence;
using Broadcast.Core;
using Microsoft.EntityFrameworkCore;

namespace Broadcast.Infrastructure.Persistence;

public sealed class SqliteAlarmHistoryRepository(AppDbContext dbContext) : IAlarmHistoryRepository
{
    public const int MaxQueryLimit = 1000;

    public async Task AddRangeAsync(
        IReadOnlyCollection<AlarmHistoryEntry> entries,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entries);

        if (entries.Count == 0)
        {
            return;
        }

        var entities = entries.Select(AlarmHistoryEntity.FromDomain);
        await dbContext.AlarmHistory.AddRangeAsync(entities, cancellationToken).ConfigureAwait(false);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<AlarmHistoryEntry>> QueryAsync(
        string? deviceId = null,
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        var clampedLimit = Math.Clamp(limit, 1, MaxQueryLimit);

        IQueryable<AlarmHistoryEntity> query = dbContext.AlarmHistory.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(deviceId))
        {
            query = query.Where(e => e.DeviceId == deviceId);
        }

        var entities = await query
            .OrderByDescending(e => e.RaisedAt)
            .ThenByDescending(e => e.Id)
            .Take(clampedLimit)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return entities.Select(e => e.ToDomain()).ToArray();
    }

    public async Task<int> DeleteOlderThanAsync(DateTimeOffset cutoff, CancellationToken cancellationToken = default)
    {
        var cutoffUtc = cutoff.ToUniversalTime();
        return await dbContext.AlarmHistory
            .Where(e => e.RaisedAt < cutoffUtc)
            .ExecuteDeleteAsync(cancellationToken)
            .ConfigureAwait(false);
    }
}
