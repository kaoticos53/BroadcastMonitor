using Broadcast.Core;

namespace Broadcast.Contracts;

public interface IIntercomPanelControl
{
    Task<IntercomPanelState> GetPanelStateAsync(CancellationToken cancellationToken = default);

    Task<IntercomPanelState> SetKeyAsync(
        int keyIndex,
        bool pressed,
        CancellationToken cancellationToken = default);

    IAsyncEnumerable<ReadOnlyMemory<byte>> SubscribeAudioAsync(
        CancellationToken cancellationToken = default);
}
