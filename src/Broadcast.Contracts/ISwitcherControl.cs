using Broadcast.Core;

namespace Broadcast.Contracts;

public interface ISwitcherControl
{
    Task<SwitcherState> GetStateAsync(CancellationToken cancellationToken = default);
    Task<SwitcherState> SelectPreviewAsync(int sourceIndex, CancellationToken cancellationToken = default);
    Task<SwitcherState> SelectProgramAsync(int sourceIndex, CancellationToken cancellationToken = default);
    Task<SwitcherState> CutAsync(CancellationToken cancellationToken = default);
}
