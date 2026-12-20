using Broadcast.Contracts.Persistence;
using Broadcast.Core;
using Microsoft.EntityFrameworkCore;

namespace Broadcast.Infrastructure.Persistence;

public sealed class SqliteTelemetryHistoryRepository(AppDbContext dbContext) : ITelemetryHistoryRepository
{
    public async Task AddRangeAsync(
        IReadOnlyCollection<TelemetrySample> samples,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(samples);

        if (samples.Count == 0)
        {
            return;
        }

        var entities = samples.Select(TelemetrySampleEntity.FromDomain);
        await dbContext.TelemetrySamples.AddRangeAsync(entities, cancellationToken).ConfigureAwait(false);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<TelemetrySample>> QueryAsync(
        string deviceId,
        string? parameterId = null,
        DateTimeOffset? from = null,
        DateTimeOffset? to = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);

        IQueryable<TelemetrySampleEntity> query = dbContext.TelemetrySamples
            .AsNoTracking()
            .Where(s => s.DeviceId == deviceId);

        if (!string.IsNullOrWhiteSpace(parameterId))
        {
            query = query.Where(s => s.ParameterId == parameterId);
        }

        if (from.HasValue)
        {
            var fromValue = from.Value.ToUniversalTime();
            query = query.Where(s => s.Timestamp >= fromValue);
        }

        if (to.HasValue)
        {
            var toValue = to.Value.ToUniversalTime();
            query = query.Where(s => s.Timestamp <= toValue);
        }

        var entities = await query
            .OrderBy(s => s.Timestamp)
            .ThenBy(s => s.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return entities.Select(e => e.ToDomain()).ToArray();
    }

    public async Task<int> DeleteOlderThanAsync(DateTimeOffset cutoff, CancellationToken cancellationToken = default)
    {
        var cutoffUtc = cutoff.ToUniversalTime();
        return await dbContext.TelemetrySamples
            .Where(s => s.Timestamp < cutoffUtc)
            .ExecuteDeleteAsync(cancellationToken)
            .ConfigureAwait(false);
    }
}
