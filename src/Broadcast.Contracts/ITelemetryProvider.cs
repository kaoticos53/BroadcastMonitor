using Broadcast.Core;

namespace Broadcast.Contracts;

public interface ITelemetryProvider
{
    Task<IReadOnlyList<Parameter>> PollParametersAsync(CancellationToken cancellationToken = default);
}
