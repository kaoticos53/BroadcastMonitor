using Broadcast.Core;

namespace Broadcast.Tests;

public sealed class SignalPathTracerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 18, 0, 0, TimeSpan.Zero);

    private static TopologyLayout BuildStudioLayout() => new(
        Nodes:
        [
            new TopologyNodePosition("cam-1", 0, 0, TopologyNodeKind.VirtualSource, "CAM 1"),
            new TopologyNodePosition("cam-2", 0, 120, TopologyNodeKind.VirtualSource, "CAM 2"),
            new TopologyNodePosition("mic-1", 0, 220, TopologyNodeKind.VirtualSource, "MIC 1"),
            new TopologyNodePosition("vh-1", 250, 40, TopologyNodeKind.Device, "Videohub"),
            new TopologyNodePosition("swp-1", 520, 40, TopologyNodeKind.Device, "SW-P-08"),
            new TopologyNodePosition("nmos-1", 780, 40, TopologyNodeKind.Device, "NMOS IP"),
            new TopologyNodePosition("tsl-1", 1040, 40, TopologyNodeKind.Device, "TSL MV"),
            new TopologyNodePosition("ups-1", 250, 260, TopologyNodeKind.Device, "UPS MCR"),
            new TopologyNodePosition("ctrl-1", 520, 260, TopologyNodeKind.Device, "Control PC")
        ],
        Edges:
        [
            new TopologyEdge("e-cam1-vh", "cam-1", "vh-1", "CAM 1 SDI", SignalType.Sdi, SourcePortIndex: 0, TargetPortIndex: 0, Level: "Video"),
            new TopologyEdge("e-cam2-vh", "cam-2", "vh-1", "CAM 2 SDI", SignalType.Sdi, SourcePortIndex: 0, TargetPortIndex: 1, Level: "Video"),
            new TopologyEdge("e-mic1-vh", "mic-1", "vh-1", "MIC 1 Audio", SignalType.Audio, SourcePortIndex: 0, TargetPortIndex: 1, Level: "Audio"),
            new TopologyEdge("e-vh-swp-a", "vh-1", "swp-1", "Tie A", SignalType.Sdi, SourcePortIndex: 2, TargetPortIndex: 1, Level: "Video"),
            new TopologyEdge("e-vh-swp-b", "vh-1", "swp-1", "Tie B (Audio)", SignalType.Audio, SourcePortIndex: 3, TargetPortIndex: 2, Level: "Audio"),
            new TopologyEdge("e-swp-nmos", "swp-1", "nmos-1", "SDI->IP", SignalType.St2110, SourcePortIndex: 4, TargetPortIndex: 0, Level: "Video"),
            new TopologyEdge("e-nmos-tsl", "nmos-1", "tsl-1", "MV Feed", SignalType.Tally, SourcePortIndex: 0, TargetPortIndex: 0, Level: "Video"),
            new TopologyEdge("e-ups-vh", "ups-1", "vh-1", "AC Feed", SignalType.Power),
            new TopologyEdge("e-ctrl-vh", "ctrl-1", "vh-1", "Ethernet", SignalType.Control)
        ],
        UpdatedAt: Now,
        Id: "studio-a",
        Name: "Studio A");

    private static Dictionary<string, SignalDeviceState> BuildHealthyStates() => new(StringComparer.Ordinal)
    {
        ["vh-1"] = new("vh-1", ConnectionState.Connected, [],
        [
            new Crosspoint("vh-1", DestinationIndex: 2, SourceIndex: 0, Level: "Video"),
            new Crosspoint("vh-1", DestinationIndex: 3, SourceIndex: 1, Level: "Audio")
        ]),
        ["swp-1"] = new("swp-1", ConnectionState.Connected, [],
        [
            new Crosspoint("swp-1", DestinationIndex: 4, SourceIndex: 1, Level: "Video"),
            new Crosspoint("swp-1", DestinationIndex: 5, SourceIndex: 2, Level: "Audio")
        ]),
        ["nmos-1"] = new("nmos-1", ConnectionState.Connected, [],
        [
            new Crosspoint("nmos-1", DestinationIndex: 0, SourceIndex: 0, Level: "Video")
        ]),
        ["tsl-1"] = new("tsl-1", ConnectionState.Connected, [], []),
        ["ups-1"] = new("ups-1", ConnectionState.Connected, [], []),
        ["ctrl-1"] = new("ctrl-1", ConnectionState.Connected, [], [])
    };

    [Fact]
    public void TraceEdge_FollowsMultiHopVideoPath_RespectingPortsAndLevel()
    {
        var layout = BuildStudioLayout();
        var states = BuildHealthyStates();

        var trace = SignalPathTracer.TraceEdge(layout, states, "e-vh-swp-a");

        Assert.Contains("cam-1", trace.NodeIds);
        Assert.Contains("vh-1", trace.NodeIds);
        Assert.Contains("swp-1", trace.NodeIds);
        Assert.Contains("nmos-1", trace.NodeIds);
        Assert.Contains("tsl-1", trace.NodeIds);

        Assert.DoesNotContain("cam-2", trace.NodeIds);
        Assert.DoesNotContain("ctrl-1", trace.NodeIds);
        Assert.DoesNotContain("ups-1", trace.NodeIds);

        Assert.Contains("e-cam1-vh", trace.EdgeIds);
        Assert.Contains("e-vh-swp-a", trace.EdgeIds);
        Assert.Contains("e-swp-nmos", trace.EdgeIds);
        Assert.Contains("e-nmos-tsl", trace.EdgeIds);
        Assert.DoesNotContain("e-vh-swp-b", trace.EdgeIds);
        Assert.DoesNotContain("e-cam2-vh", trace.EdgeIds);
        Assert.DoesNotContain("e-ctrl-vh", trace.EdgeIds);

        Assert.NotEmpty(trace.UpstreamHops);
        Assert.NotEmpty(trace.DownstreamHops);
    }

    [Fact]
    public void TraceNode_RespectsLevelAndIgnoresUnmatchedPorts()
    {
        var layout = BuildStudioLayout();
        var states = BuildHealthyStates();

        var traceAudio = SignalPathTracer.TraceNode(layout, states, "vh-1", portIndex: 3, isOutputPort: true, level: "Audio");

        Assert.Contains("mic-1", traceAudio.NodeIds);
        Assert.Contains("vh-1", traceAudio.NodeIds);
        Assert.Contains("swp-1", traceAudio.NodeIds);
        Assert.Contains("e-mic1-vh", traceAudio.EdgeIds);
        Assert.Contains("e-vh-swp-b", traceAudio.EdgeIds);
        Assert.DoesNotContain("cam-2", traceAudio.NodeIds);
        Assert.DoesNotContain("e-cam2-vh", traceAudio.EdgeIds);
        Assert.DoesNotContain("e-vh-swp-a", traceAudio.EdgeIds);
        Assert.DoesNotContain("nmos-1", traceAudio.NodeIds);
    }

    [Fact]
    public void TraceNode_WithBidirectionalCycle_TerminatesCleanly()
    {
        var layout = new TopologyLayout(
            Nodes:
            [
                new TopologyNodePosition("r-a", 0, 0),
                new TopologyNodePosition("r-b", 250, 0)
            ],
            Edges:
            [
                new TopologyEdge("e-ab", "r-a", "r-b", "A->B", SignalType.Sdi, 0, 0, "Video"),
                new TopologyEdge("e-ba", "r-b", "r-a", "B->A", SignalType.Sdi, 0, 0, "Video")
            ],
            UpdatedAt: Now);

        var states = new Dictionary<string, SignalDeviceState>(StringComparer.Ordinal)
        {
            ["r-a"] = new("r-a", ConnectionState.Connected, [], [new Crosspoint("r-a", 0, 0, "Video")]),
            ["r-b"] = new("r-b", ConnectionState.Connected, [], [new Crosspoint("r-b", 0, 0, "Video")])
        };

        var trace = SignalPathTracer.TraceEdge(layout, states, "e-ab");

        Assert.Contains("r-a", trace.NodeIds);
        Assert.Contains("r-b", trace.NodeIds);
        Assert.Contains("e-ab", trace.EdgeIds);
        Assert.Contains("e-ba", trace.EdgeIds);
    }

    [Fact]
    public void ComputeDownstreamImpact_PropagatesFaultFromPowerAndCriticalAlarm_IgnoringControl()
    {
        var layout = BuildStudioLayout();
        var states = BuildHealthyStates();

        // UPS has active Critical alarm -> impacts vh-1 -> swp-1 -> nmos-1 -> tsl-1
        states["ups-1"] = new("ups-1", ConnectionState.Connected,
        [
            new Alarm("a-ups-1", "ups-1", "BATT_CRIT", AlarmSeverity.Critical, "Battery depleted", AlarmState.Active, Now)
        ], []);

        // Control PC is disconnected -> should NOT propagate as signal/power impact
        states["ctrl-1"] = new("ctrl-1", ConnectionState.Disconnected, [], []);

        var impact = SignalPathTracer.ComputeDownstreamImpact(layout, states);

        Assert.Contains("ups-1", impact.RootCauseNodeIds);
        Assert.Contains("ctrl-1", impact.RootCauseNodeIds);

        Assert.Contains("vh-1", impact.ImpactedNodeIds);
        Assert.Contains("swp-1", impact.ImpactedNodeIds);
        Assert.Contains("nmos-1", impact.ImpactedNodeIds);
        Assert.Contains("tsl-1", impact.ImpactedNodeIds);
        Assert.DoesNotContain("cam-1", impact.ImpactedNodeIds);

        Assert.Contains("e-ups-vh", impact.ImpactedEdgeIds);
        Assert.Contains("e-vh-swp-a", impact.ImpactedEdgeIds);
        Assert.Contains("e-swp-nmos", impact.ImpactedEdgeIds);
        Assert.Contains("e-nmos-tsl", impact.ImpactedEdgeIds);
        Assert.DoesNotContain("e-ctrl-vh", impact.ImpactedEdgeIds);
    }
}
