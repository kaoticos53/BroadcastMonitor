using Broadcast.Core;

namespace Broadcast.Contracts;

public interface ITieLineRoutingService
{
    Task<TieLineRoutePlan> PlanRouteAsync(TieLineRouteRequest request, CancellationToken cancellationToken = default);
    Task<TieLineExecutionResult> ExecuteRouteAsync(TieLineRouteRequest request, CancellationToken cancellationToken = default);
}
