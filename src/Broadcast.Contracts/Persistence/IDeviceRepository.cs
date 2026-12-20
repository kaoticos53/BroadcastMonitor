using Broadcast.Core;

namespace Broadcast.Contracts.Persistence;

public interface IDeviceRepository
{
    Task<IReadOnlyList<Device>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<Device?> GetByIdAsync(string deviceId, CancellationToken cancellationToken = default);
    Task UpsertAsync(Device device, CancellationToken cancellationToken = default);
    Task<bool> DeleteAsync(string deviceId, CancellationToken cancellationToken = default);
}
