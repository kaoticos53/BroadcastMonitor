using Broadcast.Core;

namespace Broadcast.Contracts.Persistence;

public interface ITopologyRepository
{
    Task<TopologyLayout> GetAsync(CancellationToken cancellationToken = default);
    Task<TopologyLayout> SaveAsync(TopologyLayout layout, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<TopologySummary>> ListAsync(CancellationToken cancellationToken = default);
    Task<TopologyLayout?> GetByIdAsync(string topologyId, CancellationToken cancellationToken = default);
    Task<TopologyLayout> SaveAsync(string topologyId, TopologyLayout layout, CancellationToken cancellationToken = default);
    Task<bool> DeleteAsync(string topologyId, CancellationToken cancellationToken = default);
}
