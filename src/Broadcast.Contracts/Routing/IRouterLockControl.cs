using Broadcast.Core;

namespace Broadcast.Contracts;

public interface IRouterLockControl
{
    Task<Crosspoint> SetOutputLockAsync(
        int destinationIndex,
        bool isLocked,
        string level = "Video",
        bool forceUnlock = false,
        CancellationToken cancellationToken = default);
}
