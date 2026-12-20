using Broadcast.Core;

namespace Broadcast.Contracts;

public interface ITallyDisplay
{
    Task<IReadOnlyList<UmdUpdate>> GetDisplaysAsync(CancellationToken cancellationToken = default);
    Task SendUmdAsync(UmdUpdate update, CancellationToken cancellationToken = default);
}
