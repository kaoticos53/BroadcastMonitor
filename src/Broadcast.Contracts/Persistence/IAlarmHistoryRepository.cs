using Broadcast.Core;

namespace Broadcast.Contracts.Persistence;

public interface IAlarmHistoryRepository
{
    Task AddRangeAsync(IReadOnlyCollection<AlarmHistoryEntry> entries, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AlarmHistoryEntry>> QueryAsync(
        string? deviceId = null,
        int limit = 100,
        CancellationToken cancellationToken = default);

    Task<int> DeleteOlderThanAsync(DateTimeOffset cutoff, CancellationToken cancellationToken = default);
}
