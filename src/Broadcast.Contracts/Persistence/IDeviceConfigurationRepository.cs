using Broadcast.Core;

namespace Broadcast.Contracts.Persistence;

public interface IDeviceConfigurationRepository
{
    Task<IReadOnlyList<DeviceConfiguration>> GetAllAsync(
        bool? enabledOnly = null,
        CancellationToken cancellationToken = default);

    Task<DeviceConfiguration?> GetByIdAsync(string id, CancellationToken cancellationToken = default);
    Task UpsertAsync(DeviceConfiguration configuration, CancellationToken cancellationToken = default);
    Task<bool> DeleteAsync(string id, CancellationToken cancellationToken = default);
}
