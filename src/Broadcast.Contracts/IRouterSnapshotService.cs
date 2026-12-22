using Broadcast.Core;

namespace Broadcast.Contracts;

public interface IRouterSnapshotService
{
    Task<RouterSnapshot> CaptureAsync(string deviceId, string name, string? description = null, CancellationToken cancellationToken = default);
    Task<RouterSnapshotDiff> DiffAsync(string deviceId, string snapshotId, CancellationToken cancellationToken = default);
    Task<RouterRestoreResult> RestoreAsync(string deviceId, string snapshotId, RouterRestoreScope scope, bool forceUnlock = false, CancellationToken cancellationToken = default);
}
