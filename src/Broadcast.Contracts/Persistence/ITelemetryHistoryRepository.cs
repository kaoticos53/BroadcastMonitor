using Broadcast.Core;

namespace Broadcast.Contracts.Persistence;

public interface ITelemetryHistoryRepository
{
    Task AddRangeAsync(IReadOnlyCollection<TelemetrySample> samples, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<TelemetrySample>> QueryAsync(
        string deviceId,
        string? parameterId = null,
        DateTimeOffset? from = null,
        DateTimeOffset? to = null,
        CancellationToken cancellationToken = default);

    Task<int> DeleteOlderThanAsync(DateTimeOffset cutoff, CancellationToken cancellationToken = default);
}
