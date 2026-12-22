namespace Broadcast.Core;

public enum SignalType
{
    Generic = 0,
    Sdi = 1,
    St2110 = 2,
    Audio = 3,
    Tally = 4,
    Control = 5,
    Power = 6,
    Reference = 7
}

public enum TopologyNodeKind
{
    Device = 0,
    VirtualSource = 1,
    VirtualDestination = 2,
    Group = 3
}

public sealed record TopologyNodePosition(
    string DeviceId,
    double X,
    double Y,
    TopologyNodeKind Kind = TopologyNodeKind.Device,
    string? Label = null,
    string? Subtitle = null,
    string? GroupId = null);

public sealed record TopologyEdge(
    string Id,
    string SourceDeviceId,
    string TargetDeviceId,
    string? Label = null,
    SignalType SignalType = SignalType.Generic,
    int? SourcePortIndex = null,
    int? TargetPortIndex = null,
    string? Level = null);

public sealed record TopologyLayout(
    IReadOnlyList<TopologyNodePosition> Nodes,
    IReadOnlyList<TopologyEdge> Edges,
    DateTimeOffset UpdatedAt,
    string Id = "default",
    string Name = "Default",
    string? Description = null);

public sealed record TopologySummary(
    string Id,
    string Name,
    string? Description,
    int NodeCount,
    int EdgeCount,
    DateTimeOffset UpdatedAt);
