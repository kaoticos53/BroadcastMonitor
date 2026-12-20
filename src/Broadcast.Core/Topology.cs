namespace Broadcast.Core;

public sealed record TopologyNodePosition(
    string DeviceId,
    double X,
    double Y);

public sealed record TopologyEdge(
    string Id,
    string SourceDeviceId,
    string TargetDeviceId,
    string? Label = null);

public sealed record TopologyLayout(
    IReadOnlyList<TopologyNodePosition> Nodes,
    IReadOnlyList<TopologyEdge> Edges,
    DateTimeOffset UpdatedAt);
