using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Broadcast.Api.Models;
using Broadcast.Core;

namespace Broadcast.Tests;

public sealed class TopologyDrcTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public void TopologyDrcAnalyzer_DetectsIncompatibleLinksSyncLoopsBoundaryMismatchesAndCriticalNcPorts()
    {
        var bpSdi = new DeviceBlueprint(
            Id: "bp-sdi",
            Name: "SDI Device",
            Role: DeviceRole.Mcr,
            DriverType: "Videohub",
            ControlTransport: ControlTransportKind.Tcp,
            DefaultPort: 9990,
            ControlProtocol: "Videohub",
            Description: "Test",
            Ports:
            [
                new PortBlueprint(0, "SDI IN 1", RouterPortDirection.Input, PortMediaType.Sdi3G),
                new PortBlueprint(1, "AC IN", RouterPortDirection.Input, PortMediaType.AcPower)
            ]);

        var bpEth = new DeviceBlueprint(
            Id: "bp-eth",
            Name: "ETH Device",
            Role: DeviceRole.Production,
            DriverType: "Prtp",
            ControlTransport: ControlTransportKind.Udp,
            DefaultPort: 8087,
            ControlProtocol: "PRTP",
            Description: "Test",
            Ports:
            [
                new PortBlueprint(0, "ETH OUT", RouterPortDirection.Output, PortMediaType.EthernetControl)
            ]);

        var root = new TopologyLayout(
            Id: "default",
            Name: "Estudio",
            Nodes:
            [
                new TopologyNodePosition("eth-1", 0, 0, TopologyNodeKind.Device, "ETH-1"),
                new TopologyNodePosition("sdi-1", 300, 0, TopologyNodeKind.Device, "SDI-1"),
                new TopologyNodePosition(
                    "sub-1", 600, 0, TopologyNodeKind.Subsystem, "RACK",
                    ChildTopologyId: "rack-1",
                    BoundaryPorts: [new BoundaryPortRef("bp-missing", "SDI 1", RouterPortDirection.Input, SignalType.Sdi)])
            ],
            Edges:
            [
                new TopologyEdge("e-bad", "eth-1", "sdi-1", SourcePortIndex: 0, TargetPortIndex: 0, SignalType: SignalType.Ethernet),
                new TopologyEdge("e-sync-1", "eth-1", "sdi-1", SignalType: SignalType.Reference),
                new TopologyEdge("e-sync-2", "sdi-1", "eth-1", SignalType: SignalType.Reference)
            ],
            UpdatedAt: DateTimeOffset.UtcNow);

        var child = new TopologyLayout(
            Id: "rack-1",
            Name: "Rack 1",
            ParentTopologyId: "default",
            Nodes: [],
            Edges: [],
            UpdatedAt: DateTimeOffset.UtcNow);

        var report = TopologyDrcAnalyzer.Analyze(
            [root, child],
            new Dictionary<string, DeviceBlueprint>
            {
                ["sdi-1"] = bpSdi,
                ["eth-1"] = bpEth
            });

        Assert.True(report.ErrorCount >= 2);
        Assert.Contains(report.Findings, f => f.RuleCode == "INCOMPATIBLE_LINK" && f.EdgeId == "e-bad");
        Assert.Contains(report.Findings, f => f.RuleCode == "SYNC_LOOP");
        Assert.Contains(report.Findings, f => f.RuleCode == "BOUNDARY_MISMATCH" && f.NodeId == "sub-1");
        Assert.Contains(report.Findings, f => f.RuleCode == "CRITICAL_NC_PORT" && f.NodeId == "sdi-1");
    }

    [Fact]
    public async Task TopologyDrcEndpoint_ReturnsGlobalReport()
    {
        await using var factory = new BroadcastApiFactory();
        await factory.InitializeAsync();
        using var client = factory.CreateClient();

        var resp = await client.GetAsync("/api/topology/drc");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        var report = await resp.Content.ReadFromJsonAsync<TopologyDrcReport>(JsonOptions);
        Assert.NotNull(report);
        Assert.NotNull(report!.Findings);
    }
}
