using Broadcast.Core;

namespace Broadcast.Contracts;

public interface IMediaRecorderControl
{
    Task<MediaRecorderState> GetRecorderStateAsync(CancellationToken cancellationToken = default);
    Task PlayAsync(int speed = 100, CancellationToken cancellationToken = default);
    Task StopAsync(CancellationToken cancellationToken = default);
    Task RecordAsync(string? clipName = null, CancellationToken cancellationToken = default);
    Task SelectSlotAsync(int slotId, CancellationToken cancellationToken = default);
    Task SelectClipAsync(int clipId, CancellationToken cancellationToken = default);
}
