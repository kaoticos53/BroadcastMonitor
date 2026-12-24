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
    Reference = 7,
    AudioAnalog = 8,
    AudioAes = 9,
    AudioDante = 10,
    Hdmi = 11,
    Ethernet = 12,
    Rf = 13
}

public enum TopologyNodeKind
{
    Device = 0,
    VirtualSource = 1,
    VirtualDestination = 2,
    Group = 3,
    Subsystem = 4,
    OffPageConnector = 5
}

public enum TopologyViewLevel
{
    Detail = 0,
    Macro = 1
}

public sealed record BoundaryPortRef(
    string Id,
    string Label,
    RouterPortDirection Direction,
    SignalType SignalType = SignalType.Generic,
    string? PortGroup = null,
    string? WireLabel = null,
    string? OffPageNodeId = null,
    string? TargetLabel = null);

public sealed record TopologyNodePosition(
    string DeviceId,
    double X,
    double Y,
    TopologyNodeKind Kind = TopologyNodeKind.Device,
    string? Label = null,
    string? Subtitle = null,
    string? GroupId = null,
    string? ChildTopologyId = null,
    string? RackLocation = null,
    string? PatchPanelRef = null,
    string? Brand = null,
    string? Model = null,
    double? Width = null,
    double? Height = null,
    IReadOnlyList<BoundaryPortRef>? BoundaryPorts = null,
    RouterPortDirection? OffPageDirection = null,
    string? OffPageTargetLabel = null,
    string? LinkedBoundaryPortId = null,
    string? LinkedTopologyId = null,
    SignalType? SignalType = null);

public sealed record TopologyEdge(
    string Id,
    string SourceDeviceId,
    string TargetDeviceId,
    string? Label = null,
    SignalType SignalType = SignalType.Generic,
    int? SourcePortIndex = null,
    int? TargetPortIndex = null,
    string? Level = null,
    string? WireLabel = null,
    string? BusGroupId = null,
    string? PortGroup = null,
    int? AggregatedCount = null,
    string? AggregatedSummary = null,
    string? SourceBoundaryPortId = null,
    string? TargetBoundaryPortId = null,
    string? ProtocolName = null);

public sealed record TopologyLayout(
    IReadOnlyList<TopologyNodePosition> Nodes,
    IReadOnlyList<TopologyEdge> Edges,
    DateTimeOffset UpdatedAt,
    string Id = "default",
    string Name = "Default",
    string? Description = null,
    string? ParentTopologyId = null,
    TopologyViewLevel ViewLevel = TopologyViewLevel.Detail);

public sealed record TopologySummary(
    string Id,
    string Name,
    string? Description,
    int NodeCount,
    int EdgeCount,
    DateTimeOffset UpdatedAt,
    string? ParentTopologyId = null,
    TopologyViewLevel ViewLevel = TopologyViewLevel.Detail);
