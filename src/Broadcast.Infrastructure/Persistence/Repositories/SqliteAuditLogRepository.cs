using Broadcast.Contracts.Persistence;
using Broadcast.Core;
using Microsoft.EntityFrameworkCore;

namespace Broadcast.Infrastructure.Persistence;

public sealed class SqliteAuditLogRepository(AppDbContext dbContext) : IAuditLogRepository
{
    public async Task AppendAsync(AuditLogEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);

        var entity = new AuditLogEntity
        {
            Timestamp = entry.Timestamp,
            Actor = string.IsNullOrWhiteSpace(entry.Actor) ? "unknown" : entry.Actor,
            Role = string.IsNullOrWhiteSpace(entry.Role) ? "Unknown" : entry.Role,
            Action = entry.Action,
            TargetId = entry.TargetId,
            Details = entry.Details,
            Succeeded = entry.Succeeded
        };

        await dbContext.AuditLogs.AddAsync(entity, cancellationToken).ConfigureAwait(false);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<AuditLogEntry>> QueryAsync(
        string? action = null,
        string? actor = null,
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        var effectiveLimit = Math.Clamp(limit, 1, 1000);
        IQueryable<AuditLogEntity> query = dbContext.AuditLogs.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(action))
        {
            var normalizedAction = action.Trim();
            query = query.Where(e => e.Action == normalizedAction);
        }

        if (!string.IsNullOrWhiteSpace(actor))
        {
            var normalizedActor = actor.Trim();
            query = query.Where(e => e.Actor == normalizedActor);
        }

        var entities = await query
            .OrderByDescending(e => e.Timestamp)
            .ThenByDescending(e => e.Id)
            .Take(effectiveLimit)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return entities.Select(ToDomain).ToArray();
    }

    public async Task<int> DeleteOlderThanAsync(DateTimeOffset cutoff, CancellationToken cancellationToken = default)
    {
        return await dbContext.AuditLogs
            .Where(e => e.Timestamp < cutoff)
            .ExecuteDeleteAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    private static AuditLogEntry ToDomain(AuditLogEntity entity) =>
        new(
            Id: entity.Id,
            Timestamp: entity.Timestamp,
            Actor: entity.Actor,
            Role: entity.Role,
            Action: entity.Action,
            TargetId: entity.TargetId,
            Details: entity.Details,
            Succeeded: entity.Succeeded);
}
