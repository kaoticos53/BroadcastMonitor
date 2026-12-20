using Broadcast.Core;

namespace Broadcast.Contracts.Persistence;

public interface ISalvoRepository
{
    Task<IReadOnlyList<RoutingSalvo>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<RoutingSalvo?> GetByIdAsync(string id, CancellationToken cancellationToken = default);
    Task<RoutingSalvo> UpsertAsync(RoutingSalvo salvo, CancellationToken cancellationToken = default);
    Task<bool> DeleteAsync(string id, CancellationToken cancellationToken = default);
}
