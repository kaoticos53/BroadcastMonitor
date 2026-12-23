using Broadcast.Core;

namespace Broadcast.Contracts;

public interface ISignalSourceProvider
{
    Task<IReadOnlyList<SignalEssence>> GetOutputEssencesAsync(CancellationToken cancellationToken = default);
    Task<SignalEssence> SetSimulatedSignalStateAsync(
        int portIndex,
        SignalPresence presence,
        bool syncLocked = true,
        CancellationToken cancellationToken = default);
    Task<SignalEssence> SetSignalNameAsync(
        int portIndex,
        string signalName,
        CancellationToken cancellationToken = default);
}
