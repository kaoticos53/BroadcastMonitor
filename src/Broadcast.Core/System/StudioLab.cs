namespace Broadcast.Core;

public sealed record LabSalvoSpec(
    string Id,
    string Name,
    IReadOnlyList<SalvoEntry> Entries,
    string? Description = null);

public sealed record StudioLabScenario(
    string Id,
    string Name,
    string Description,
    string Mode,
    string TopologyId,
    string TopologyName,
    IReadOnlyList<DeviceConfiguration> Devices,
    IReadOnlyList<TopologyNodePosition> TopologyNodes,
    IReadOnlyList<TopologyEdge> TopologyEdges,
    IReadOnlyList<LabSalvoSpec> Salvos,
    string? SimulatorCommandHint = null);

public sealed record LabApplyResult(
    string ScenarioId,
    string TopologyId,
    int DevicesApplied,
    int NodesApplied,
    int EdgesApplied,
    int SalvosApplied,
    IReadOnlyList<string> Warnings,
    DateTimeOffset AppliedAt);

public sealed record LabFaultRequest(
    string DeviceId,
    string FaultType,
    int? LatencyMs = null,
    int? InputIndex = null);

public sealed record LabFaultResult(
    string DeviceId,
    string FaultType,
    string Target,
    bool Succeeded,
    string Message);
