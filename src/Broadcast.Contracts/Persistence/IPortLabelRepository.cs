using Broadcast.Core;

namespace Broadcast.Contracts.Persistence;

public interface IPortLabelRepository
{
    Task<IReadOnlyList<PortLabelConfig>> GetByDeviceAsync(string deviceId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PortLabelConfig>> GetAllAsync(CancellationToken cancellationToken = default);
    Task UpsertAsync(PortLabelConfig config, CancellationToken cancellationToken = default);
    Task<bool> DeleteAsync(
        string deviceId,
        RouterPortDirection direction,
        string level,
        int portIndex,
        CancellationToken cancellationToken = default);
}
