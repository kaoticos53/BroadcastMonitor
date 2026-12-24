using Broadcast.Core;

namespace Broadcast.Contracts.Persistence;

public interface IPlantPresetRepository
{
    Task<IReadOnlyList<PlantPresetSummary>> ListAsync(CancellationToken cancellationToken = default);
    Task<PlantPreset?> GetByIdAsync(string id, CancellationToken cancellationToken = default);
    Task<PlantPresetSummary> SaveAsync(PlantPreset preset, CancellationToken cancellationToken = default);
    Task<bool> DeleteAsync(string id, CancellationToken cancellationToken = default);
}
