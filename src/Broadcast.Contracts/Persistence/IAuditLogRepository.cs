using Broadcast.Core;

namespace Broadcast.Contracts.Persistence;

public interface IAuditLogRepository
{
    Task AppendAsync(AuditLogEntry entry, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AuditLogEntry>> QueryAsync(
        string? action = null,
        string? actor = null,
        int limit = 100,
        CancellationToken cancellationToken = default);

    Task<int> DeleteOlderThanAsync(DateTimeOffset cutoff, CancellationToken cancellationToken = default);
}
