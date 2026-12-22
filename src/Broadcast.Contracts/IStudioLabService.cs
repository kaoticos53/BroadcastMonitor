using Broadcast.Core;

namespace Broadcast.Contracts;

public interface IStudioLabService
{
    Task<IReadOnlyList<StudioLabScenario>> ListScenariosAsync(CancellationToken cancellationToken = default);
    Task<LabApplyResult?> ApplyScenarioAsync(string scenarioId, CancellationToken cancellationToken = default);
    Task<LabFaultResult> InjectFaultAsync(LabFaultRequest request, CancellationToken cancellationToken = default);
}
