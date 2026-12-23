using Broadcast.Core;

namespace Broadcast.Tests;

public sealed class SignalLabelResolverTests
{
    [Fact]
    public void ResolveLocalLabel_RespectsPrecedenceOrder()
    {
        Assert.Equal("ALIAS", SignalLabelResolver.ResolveLocalLabel(" ALIAS ", "NATIVE", "BLUEPRINT", RouterPortDirection.Input, 0));
        Assert.Equal("NATIVE", SignalLabelResolver.ResolveLocalLabel("  ", " NATIVE ", "BLUEPRINT", RouterPortDirection.Input, 0));
        Assert.Equal("BLUEPRINT", SignalLabelResolver.ResolveLocalLabel(null, null, " BLUEPRINT ", RouterPortDirection.Output, 2));
        Assert.Equal("IN 4", SignalLabelResolver.ResolveLocalLabel(null, null, null, RouterPortDirection.Input, 3));
        Assert.Equal("OUT 5", SignalLabelResolver.ResolveLocalLabel(null, null, null, RouterPortDirection.Output, 4));
    }

    [Fact]
    public void ResolveTopologyPortLabels_TracesMultiHopCascadeWithoutSignalSourceProvider()
    {
        var now = DateTimeOffset.UtcNow;
        var layout = new TopologyLayout(
            Nodes:
            [
                new TopologyNodePosition("cam-1", 0, 0, TopologyNodeKind.Device, "Studio Cam 1"),
                new TopologyNodePosition("vh-a", 200, 0, TopologyNodeKind.Device, "Router A"),
                new TopologyNodePosition("vh-b", 400, 0, TopologyNodeKind.Device, "Router B"),
                new TopologyNodePosition("mv-1", 600, 0, TopologyNodeKind.Device, "Multiviewer")
            ],
            Edges:
            [
                new TopologyEdge("e1", "cam-1", "vh-a", "SDI", SignalType.Sdi, SourcePortIndex: 0, TargetPortIndex: 2, Level: "Video"),
                new TopologyEdge("e2", "vh-a", "vh-b", "Tie", SignalType.Sdi, SourcePortIndex: 5, TargetPortIndex: 1, Level: "Video"),
                new TopologyEdge("e3", "vh-b", "mv-1", "Mon", SignalType.Sdi, SourcePortIndex: 3, TargetPortIndex: 0, Level: "Video")
            ],
            UpdatedAt: now,
            Id: "default");

        var deviceStates = new Dictionary<string, SignalDeviceState>
        {
            ["cam-1"] = new("cam-1", ConnectionState.Connected, [], []),
            ["vh-a"] = new("vh-a", ConnectionState.Connected, [], [
                new Crosspoint("vh-a", DestinationIndex: 5, SourceIndex: 2, Level: "Video", IsLocked: false, UpdatedAt: now)
            ]),
            ["vh-b"] = new("vh-b", ConnectionState.Connected, [], [
                new Crosspoint("vh-b", DestinationIndex: 3, SourceIndex: 1, Level: "Video", IsLocked: false, UpdatedAt: now)
            ]),
            ["mv-1"] = new("mv-1", ConnectionState.Connected, [], [])
        };

        var customLabels = new List<PortLabelConfig>
        {
            new("cam-1", RouterPortDirection.Output, "Video", 0, "CAM UHD 1", PortLabelMode.Fixed, now),
            new("vh-b", RouterPortDirection.Output, "Video", 3, "PGM TX", PortLabelMode.Fixed, now),
            new("mv-1", RouterPortDirection.Input, "Video", 0, "WIN 1", PortLabelMode.FollowUpstream, now)
        };

        var nativePorts = new Dictionary<string, IReadOnlyList<RouterPort>>
        {
            ["vh-a"] = [
                new RouterPort(2, "IN 3", RouterPortDirection.Input, "Video", false),
                new RouterPort(5, "TIE OUT 6", RouterPortDirection.Output, "Video", false)
            ],
            ["vh-b"] = [
                new RouterPort(1, "TIE IN 2", RouterPortDirection.Input, "Video", false),
                new RouterPort(3, "OUT 4", RouterPortDirection.Output, "Video", false)
            ]
        };

        var result = SignalLabelResolver.ResolveTopologyPortLabels(
            layout,
            deviceStates,
            new Dictionary<(string, int), SignalEssence>(),
            customLabels,
            nativePorts);

        var vhBOut3 = result["vh-b"].Single(p => p.Direction == RouterPortDirection.Output && p.PortIndex == 3);
        Assert.Equal("PGM TX", vhBOut3.EffectiveLabel);
        Assert.Equal("CAM UHD 1", vhBOut3.TracedSourceLabel);
        Assert.Equal("cam-1", vhBOut3.TracedSourceDeviceId);
        Assert.Equal(0, vhBOut3.TracedSourcePortIndex);
        Assert.False(vhBOut3.IsLostOrImpacted);

        var mvIn0 = result["mv-1"].Single(p => p.Direction == RouterPortDirection.Input && p.PortIndex == 0);
        Assert.Equal(PortLabelMode.FollowUpstream, mvIn0.Mode);
        Assert.Equal("CAM UHD 1", mvIn0.EffectiveLabel);
        Assert.Equal("CAM UHD 1", mvIn0.TracedSourceLabel);
    }

    [Fact]
    public void ResolveTopologyPortLabels_HandlesCyclesAndPropagatesFaultAsNoSignal()
    {
        var now = DateTimeOffset.UtcNow;
        var layout = new TopologyLayout(
            Nodes:
            [
                new TopologyNodePosition("r-1", 0, 0, TopologyNodeKind.Device, "R1"),
                new TopologyNodePosition("r-2", 200, 0, TopologyNodeKind.Device, "R2"),
                new TopologyNodePosition("mv-1", 400, 0, TopologyNodeKind.Device, "MV")
            ],
            Edges:
            [
                new TopologyEdge("e1", "r-1", "r-2", null, SignalType.Sdi, SourcePortIndex: 0, TargetPortIndex: 0, Level: "Video"),
                new TopologyEdge("e2", "r-2", "r-1", null, SignalType.Sdi, SourcePortIndex: 0, TargetPortIndex: 0, Level: "Video"),
                new TopologyEdge("e3", "r-2", "mv-1", null, SignalType.Sdi, SourcePortIndex: 1, TargetPortIndex: 0, Level: "Video")
            ],
            UpdatedAt: now,
            Id: "default");

        var deviceStates = new Dictionary<string, SignalDeviceState>
        {
            ["r-1"] = new("r-1", ConnectionState.Disconnected, [], [
                new Crosspoint("r-1", DestinationIndex: 0, SourceIndex: 0, Level: "Video", IsLocked: false, UpdatedAt: now)
            ]),
            ["r-2"] = new("r-2", ConnectionState.Connected, [], [
                new Crosspoint("r-2", DestinationIndex: 0, SourceIndex: 0, Level: "Video", IsLocked: false, UpdatedAt: now),
                new Crosspoint("r-2", DestinationIndex: 1, SourceIndex: 0, Level: "Video", IsLocked: false, UpdatedAt: now)
            ]),
            ["mv-1"] = new("mv-1", ConnectionState.Connected, [], [])
        };

        var customLabels = new List<PortLabelConfig>
        {
            new("mv-1", RouterPortDirection.Input, "Video", 0, null, PortLabelMode.FollowUpstream, now),
            new("r-2", RouterPortDirection.Output, "Video", 2, null, PortLabelMode.FollowUpstream, now)
        };

        var result = SignalLabelResolver.ResolveTopologyPortLabels(
            layout,
            deviceStates,
            new Dictionary<(string, int), SignalEssence>(),
            customLabels,
            new Dictionary<string, IReadOnlyList<RouterPort>>());

        var mvIn0 = result["mv-1"].Single(p => p.PortIndex == 0);
        Assert.True(mvIn0.IsLostOrImpacted);
        Assert.Equal("NO SIGNAL", mvIn0.EffectiveLabel);

        // Unrouted port on a connected node with FollowUpstream reports UNROUTED (or NO SIGNAL if node itself is impacted).
        var cleanStates = new Dictionary<string, SignalDeviceState>
        {
            ["r-1"] = new("r-1", ConnectionState.Connected, [], []),
            ["r-2"] = new("r-2", ConnectionState.Connected, [], [
                new Crosspoint("r-2", DestinationIndex: 0, SourceIndex: 0, Level: "Video", IsLocked: false, UpdatedAt: now)
            ]),
            ["mv-1"] = new("mv-1", ConnectionState.Connected, [], [])
        };

        var cleanResult = SignalLabelResolver.ResolveTopologyPortLabels(
            layout,
            cleanStates,
            new Dictionary<(string, int), SignalEssence>(),
            customLabels,
            new Dictionary<string, IReadOnlyList<RouterPort>>());

        var unroutedOut2 = cleanResult["r-2"].Single(p => p.Direction == RouterPortDirection.Output && p.PortIndex == 2);
        Assert.False(unroutedOut2.IsLostOrImpacted);
        Assert.Equal("UNROUTED", unroutedOut2.EffectiveLabel);
    }
}
