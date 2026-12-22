using Broadcast.Core;

namespace Broadcast.Contracts;

public interface IDeviceCatalogProvider
{
    Task<IReadOnlyList<DeviceBlueprint>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<DeviceBlueprint?> GetByIdAsync(string blueprintId, CancellationToken cancellationToken = default);
}
