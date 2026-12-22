using Broadcast.Core;

namespace Broadcast.Contracts.Persistence;

public interface IRouterSnapshotRepository
{
    Task<IReadOnlyList<RouterSnapshot>> GetByDeviceAsync(string deviceId, CancellationToken cancellationToken = default);
    Task<RouterSnapshot?> GetByIdAsync(string snapshotId, CancellationToken cancellationToken = default);
    Task<RouterSnapshot> UpsertAsync(RouterSnapshot snapshot, CancellationToken cancellationToken = default);
    Task<bool> DeleteAsync(string snapshotId, CancellationToken cancellationToken = default);
}
