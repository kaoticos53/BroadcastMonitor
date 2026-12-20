using Broadcast.Core;

namespace Broadcast.Contracts.Persistence;

public interface ITopologyRepository
{
    Task<TopologyLayout> GetAsync(CancellationToken cancellationToken = default);
    Task<TopologyLayout> SaveAsync(TopologyLayout layout, CancellationToken cancellationToken = default);
}
