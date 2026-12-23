using Broadcast.Core;

namespace Broadcast.Contracts;

public interface ISimulatorDaemonClient
{
    Task<SimulatorDaemonStatus> GetStatusAsync(CancellationToken cancellationToken = default);

    Task<SimulatorProvisionResult> EnsureInstanceAsync(
        SimulatorProvisionRequest request,
        CancellationToken cancellationToken = default);

    Task<SimulatorOperationResult> RemoveInstanceAsync(
        string deviceId,
        CancellationToken cancellationToken = default);

    Task<SimulatorWireLogPage?> GetWireLogAsync(
        string deviceId,
        long sinceSeq = 0,
        int limit = 100,
        CancellationToken cancellationToken = default);

    Task<SimulatorOperationResult> ClearWireLogAsync(
        string deviceId,
        CancellationToken cancellationToken = default);

    Task<string?> GetStateJsonAsync(
        string deviceId,
        CancellationToken cancellationToken = default);

    Task<SimulatorOperationResult> ExecuteActionAsync(
        string deviceId,
        string actionJson,
        CancellationToken cancellationToken = default);

    Task<SimulatorOperationResult> ApplyFaultAsync(
        SimulatorFaultRequest request,
        CancellationToken cancellationToken = default);
}
