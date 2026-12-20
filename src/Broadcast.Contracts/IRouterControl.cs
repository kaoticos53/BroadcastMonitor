using Broadcast.Core;

namespace Broadcast.Contracts;

public interface IRouterControl
{
    Task<IReadOnlyList<RouterPort>> GetPortsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Crosspoint>> GetCrosspointsAsync(CancellationToken cancellationToken = default);
    Task<Crosspoint> RouteAsync(int destinationIndex, int sourceIndex, string level = "Video", CancellationToken cancellationToken = default);

    Task<Crosspoint> TakeAsync(
        int destinationIndex,
        int sourceIndex,
        string level = "Video",
        CancellationToken cancellationToken = default) =>
        RouteAsync(destinationIndex, sourceIndex, level, cancellationToken);
}
