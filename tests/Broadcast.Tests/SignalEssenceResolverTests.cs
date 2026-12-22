using Broadcast.Core;

namespace Broadcast.Tests;

public sealed class SignalEssenceResolverTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 19, 0, 0, TimeSpan.Zero);

    private static TopologyLayout BuildChainLayout() => new(
        Nodes:
        [
            new TopologyNodePosition("cam-1", 0, 0, TopologyNodeKind.VirtualSource, "CAM 1"),
            new TopologyNodePosition("cam-2", 0, 120, TopologyNodeKind.VirtualSource, "CAM 2"),
            new TopologyNodePosition("vh-1", 250, 40, TopologyNodeKind.Device, "Videohub"),
            new TopologyNodePosition("swp-1", 500, 40, TopologyNodeKind.Device, "SW-P-08"),
            new TopologyNodePosition("tx-1", 750, 40, TopologyNodeKind.Device, "Encoder TX"),
            new TopologyNodePosition("ups-1", 250, 220, TopologyNodeKind.Device, "UPS MCR"),
            new TopologyNodePosition("ctrl-1", 500, 220, TopologyNodeKind.Device, "Control PC")
        ],
        Edges:
        [
            new TopologyEdge("e-c1-vh", "cam-1", "vh-1", "CAM 1 SDI", SignalType.Sdi, 0, 0, "Video"),
            new TopologyEdge("e-c2-vh", "cam-2", "vh-1", "CAM 2 SDI", SignalType.Sdi, 0, 1, "Video"),
            new TopologyEdge("e-vh-swp", "vh-1", "swp-1", "Tie 1", SignalType.Sdi, 0, 0, "Video"),
            new TopologyEdge("e-swp-tx", "swp-1", "tx-1", "TX Main", SignalType.Sdi, 0, 0, "Video"),
            new TopologyEdge("e-ups-vh", "ups-1", "vh-1", "AC Feed", SignalType.Power),
            new TopologyEdge("e-ctrl-vh", "ctrl-1", "vh-1", "Mgmt", SignalType.Control)
        ],
        UpdatedAt: Now,
        Id: "studio-a",
        Name: "Studio A");

    private static Dictionary<string, SignalDeviceState> BuildHealthyStates(int vhSourceForDest0 = 0) =>
        new(StringComparer.Ordinal)
        {
            ["cam-1"] = new("cam-1", ConnectionState.Connected, [], []),
            ["cam-2"] = new("cam-2", ConnectionState.Connected, [], []),
            ["vh-1"] = new("vh-1", ConnectionState.Connected, [], [new Crosspoint("vh-1", 0, vhSourceForDest0, "Video")]),
            ["swp-1"] = new("swp-1", ConnectionState.Connected, [], [new Crosspoint("swp-1", 0, 0, "Video")]),
            ["tx-1"] = new("tx-1", ConnectionState.Connected, [], []),
            ["ups-1"] = new("ups-1", ConnectionState.Connected, [], []),
            ["ctrl-1"] = new("ctrl-1", ConnectionState.Connected, [], [])
        };

    private static Dictionary<(string DeviceId, int PortIndex), SignalEssence> BuildSourceEssences(
        SignalPresence cam1Presence = SignalPresence.Present) =>
        new()
        {
            [("cam-1", 0)] = new("cam-1", 0, "CAM 1 Main", "1080p50", "3G-SDI", cam1Presence, 8, -20.0, true, TallyState.Red, Now),
            [("cam-2", 0)] = new("cam-2", 0, "CAM 2 Wide", "1080p50", "3G-SDI", SignalPresence.Bars, 8, -18.0, true, TallyState.Green, Now)
        };

    [Fact]
    public void ProbePoint_ResolvesMultiHopEssence_AndUpdatesWhenCrosspointChanges()
    {
        var layout = BuildChainLayout();
        var essences = BuildSourceEssences();

        var probe1 = SignalEssenceResolver.ProbePoint(
            layout,
            BuildHealthyStates(vhSourceForDest0: 0),
            essences,
            nodeId: "tx-1",
            portIndex: 0,
            isOutputPort: false,
            level: "Video");

        Assert.NotNull(probe1.Essence);
        Assert.Equal("cam-1", probe1.Essence!.SourceDeviceId);
        Assert.Equal("CAM 1 Main", probe1.Essence.SignalName);
        Assert.Equal("1080p50", probe1.Essence.VideoFormat);
        Assert.Equal(SignalPresence.Present, probe1.Essence.Presence);
        Assert.False(probe1.IsImpacted);
        Assert.True(probe1.PathHops.Count >= 3);

        // Switch Videohub Dest 0 -> Input 1 (CAM 2)
        var probe2 = SignalEssenceResolver.ProbePoint(
            layout,
            BuildHealthyStates(vhSourceForDest0: 1),
            essences,
            nodeId: "tx-1",
            portIndex: 0,
            isOutputPort: false,
            level: "Video");

        Assert.NotNull(probe2.Essence);
        Assert.Equal("cam-2", probe2.Essence!.SourceDeviceId);
        Assert.Equal(SignalPresence.Bars, probe2.Essence.Presence);
    }

    [Fact]
    public void ProbePoint_DegradesToLossOfSignal_OnSourceLosOrUpstreamUpsFault()
    {
        var layout = BuildChainLayout();

        // 1. Source reports LOS
        var probeLos = SignalEssenceResolver.ProbePoint(
            layout,
            BuildHealthyStates(0),
            BuildSourceEssences(SignalPresence.LossOfSignal),
            "tx-1",
            portIndex: 0,
            isOutputPort: false);

        Assert.NotNull(probeLos.Essence);
        Assert.Equal(SignalPresence.LossOfSignal, probeLos.Essence!.Presence);
        Assert.True(probeLos.IsImpacted);

        // 2. Healthy source, UPS has active Critical alarm impacting Videohub -> SW-P-08 -> TX
        var states = BuildHealthyStates(0);
        states["ups-1"] = new("ups-1", ConnectionState.Connected,
        [
            new Alarm("a-ups", "ups-1", "BATT_FAIL", AlarmSeverity.Critical, "UPS offline", AlarmState.Active, Now)
        ], []);

        var probeUpsFault = SignalEssenceResolver.ProbePoint(
            layout,
            states,
            BuildSourceEssences(SignalPresence.Present),
            "tx-1",
            portIndex: 0,
            isOutputPort: false);

        Assert.NotNull(probeUpsFault.Essence);
        Assert.Equal(SignalPresence.LossOfSignal, probeUpsFault.Essence!.Presence);
        Assert.False(probeUpsFault.Essence.SyncLocked);
        Assert.True(probeUpsFault.IsImpacted);
        Assert.Contains("ups-1", probeUpsFault.ImpactReason ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ProbePoint_WithCyclicTieLines_TerminatesCleanly()
    {
        var layout = new TopologyLayout(
            Nodes: [new TopologyNodePosition("r-a", 0, 0), new TopologyNodePosition("r-b", 200, 0)],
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

        var result = SignalEssenceResolver.ProbePoint(
            layout,
            states,
            new Dictionary<(string, int), SignalEssence>(),
            "r-b",
            portIndex: 0,
            isOutputPort: false);

        Assert.Equal("r-b", result.NodeId);
        Assert.False(result.IsImpacted);
    }

    [Fact]
    public void ResolveEdgeSignals_MapsAllSignalEdges_SkippingControlAndPower()
    {
        var layout = BuildChainLayout();
        var map = SignalEssenceResolver.ResolveEdgeSignals(layout, BuildHealthyStates(0), BuildSourceEssences());

        Assert.True(map.ContainsKey("e-c1-vh"));
        Assert.True(map.ContainsKey("e-vh-swp"));
        Assert.True(map.ContainsKey("e-swp-tx"));
        Assert.Equal("CAM 1 Main", map["e-swp-tx"]?.SignalName);
        Assert.False(map.ContainsKey("e-ups-vh"));
        Assert.False(map.ContainsKey("e-ctrl-vh"));
    }
}
