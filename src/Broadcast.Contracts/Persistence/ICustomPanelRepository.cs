using Broadcast.Core;

namespace Broadcast.Contracts.Persistence;

public interface ICustomPanelRepository
{
    Task<IReadOnlyList<CustomPanelDefinition>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<CustomPanelDefinition?> GetByIdAsync(string id, CancellationToken cancellationToken = default);
    Task<CustomPanelDefinition> UpsertAsync(CustomPanelDefinition panel, CancellationToken cancellationToken = default);
    Task<bool> DeleteAsync(string id, CancellationToken cancellationToken = default);
}
