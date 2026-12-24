using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Broadcast.Api.Models;
using Broadcast.Core;

namespace Broadcast.Tests;

public sealed class TopologyHierarchyTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public void LegacyTopologyLayoutJson_DeserializesWithSafeDefaults()
    {
        const string legacyJson = """
            {
              "id": "default",
              "name": "Default",
              "nodes": [
                { "deviceId": "dev-1", "x": 100, "y": 200 }
              ],
              "edges": [
                { "id": "e1", "sourceDeviceId": "dev-1", "targetDeviceId": "dev-2", "signalType": "Sdi" }
              ],
              "updatedAt": "2026-12-20T12:00:00Z"
            }
            """;

        var layout = JsonSerializer.Deserialize<TopologyLayout>(legacyJson, JsonOptions);
        Assert.NotNull(layout);
        Assert.Null(layout!.ParentTopologyId);
        Assert.Equal(TopologyViewLevel.Detail, layout.ViewLevel);
        Assert.Single(layout.Nodes);
        Assert.Null(layout.Nodes[0].ChildTopologyId);
        Assert.Null(layout.Nodes[0].RackLocation);
        Assert.Null(layout.Nodes[0].BoundaryPorts);
        Assert.Single(layout.Edges);
        Assert.Null(layout.Edges[0].WireLabel);
        Assert.Null(layout.Edges[0].BusGroupId);
    }

    [Fact]
    public void WouldCreateCycle_RejectsSelfAndIndirectCycles_AllowsValidHierarchy()
    {
        var summaries = new[]
        {
            new TopologySummary("estudio-1", "Estudio 1", null, 2, 1, DateTimeOffset.UtcNow, ParentTopologyId: null, ViewLevel: TopologyViewLevel.Macro),
            new TopologySummary("rack-1", "Sala de Rack-1", null, 3, 2, DateTimeOffset.UtcNow, ParentTopologyId: "estudio-1", ViewLevel: TopologyViewLevel.Detail),
            new TopologySummary("cofre-1", "Cofre 1", null, 2, 1, DateTimeOffset.UtcNow, ParentTopologyId: "rack-1", ViewLevel: TopologyViewLevel.Detail)
        };

        Assert.True(TopologyHierarchy.WouldCreateCycle("rack-1", "rack-1", summaries));
        Assert.True(TopologyHierarchy.WouldCreateCycle("estudio-1", "cofre-1", summaries));
        Assert.True(TopologyHierarchy.WouldCreateCycle("estudio-1", "rack-1", summaries));
        Assert.False(TopologyHierarchy.WouldCreateCycle("cofre-2", "rack-1", summaries));
        Assert.False(TopologyHierarchy.WouldCreateCycle("rack-1", null, summaries));
        Assert.False(TopologyHierarchy.WouldCreateCycle("rack-1", "estudio-1", summaries));
    }

    [Fact]
    public void BuildBreadcrumbs_ReturnsOrderedChain_AndHandlesCyclesSafely()
    {
        var summaries = new[]
        {
            new TopologySummary("estudio-1", "Estudio 1", null, 1, 0, DateTimeOffset.UtcNow, ParentTopologyId: null, ViewLevel: TopologyViewLevel.Macro),
            new TopologySummary("rack-1", "Sala de Rack-1", null, 2, 1, DateTimeOffset.UtcNow, ParentTopologyId: "estudio-1", ViewLevel: TopologyViewLevel.Detail),
            new TopologySummary("cofre-1", "Cofre Distribucion-1", null, 2, 1, DateTimeOffset.UtcNow, ParentTopologyId: "rack-1", ViewLevel: TopologyViewLevel.Detail)
        };

        var chain = TopologyHierarchy.BuildBreadcrumbs("cofre-1", summaries);
        Assert.Equal(3, chain.Count);
        Assert.Equal("estudio-1", chain[0].Id);
        Assert.Equal(TopologyViewLevel.Macro, chain[0].ViewLevel);
        Assert.Equal("rack-1", chain[1].Id);
        Assert.Equal("cofre-1", chain[2].Id);

        var cyclic = new[]
        {
            new TopologySummary("a", "A", null, 0, 0, DateTimeOffset.UtcNow, ParentTopologyId: "b", ViewLevel: TopologyViewLevel.Detail),
            new TopologySummary("b", "B", null, 0, 0, DateTimeOffset.UtcNow, ParentTopologyId: "a", ViewLevel: TopologyViewLevel.Detail)
        };

        var cyclicChain = TopologyHierarchy.BuildBreadcrumbs("a", cyclic);
        Assert.Equal(2, cyclicChain.Count);
    }

    [Fact]
    public void ExtractAndSyncBoundaryPorts_MapsOffPageConnectorsAndAggregatesSummary()
    {
        var child = new TopologyLayout(
            Nodes:
            [
                new TopologyNodePosition(
                    "op-in-1", 40, 100, TopologyNodeKind.OffPageConnector, "CAM 1",
                    OffPageDirection: RouterPortDirection.Input,
                    OffPageTargetLabel: "DE PLATÓ EST-1",
                    LinkedBoundaryPortId: "bp-1",
                    SignalType: SignalType.Sdi),
                new TopologyNodePosition(
                    "op-in-2", 40, 180, TopologyNodeKind.OffPageConnector, "CAM 2",
                    OffPageDirection: RouterPortDirection.Input,
                    OffPageTargetLabel: "DE PLATÓ EST-1",
                    LinkedBoundaryPortId: "bp-2",
                    SignalType: SignalType.Sdi),
                new TopologyNodePosition(
                    "op-out-1", 700, 120, TopologyNodeKind.OffPageConnector, "DANTE TX",
                    OffPageDirection: RouterPortDirection.Output,
                    OffPageTargetLabel: "A SISTEMA DANTE",
                    LinkedBoundaryPortId: "bp-3",
                    SignalType: SignalType.AudioDante)
            ],
            Edges: [],
            UpdatedAt: DateTimeOffset.UtcNow,
            Id: "rack-1",
            Name: "Sala de Rack-1",
            ParentTopologyId: "estudio-1",
            ViewLevel: TopologyViewLevel.Detail);

        var extracted = TopologyHierarchy.ExtractBoundaryPortsFromChild(child);
        Assert.Equal(3, extracted.Count);
        Assert.Contains(extracted, p => p.Id == "bp-1" && p.Direction == RouterPortDirection.Input && p.SignalType == SignalType.Sdi);
        Assert.Contains(extracted, p => p.Id == "bp-3" && p.Direction == RouterPortDirection.Output && p.SignalType == SignalType.AudioDante);

        var parent = new TopologyLayout(
            Nodes:
            [
                new TopologyNodePosition("sub-rack-1", 300, 150, TopologyNodeKind.Subsystem, "SALA DE RACK-1", ChildTopologyId: "rack-1"),
                new TopologyNodePosition("sub-dante", 700, 150, TopologyNodeKind.Subsystem, "SISTEMA DANTE")
            ],
            Edges:
            [
                new TopologyEdge("macro-1", "sub-rack-1", "sub-dante", SignalType: SignalType.Sdi)
            ],
            UpdatedAt: DateTimeOffset.UtcNow,
            Id: "estudio-1",
            Name: "Estudio 1",
            ViewLevel: TopologyViewLevel.Macro);

        var synced = TopologyHierarchy.SyncSubsystemBoundaries(parent, "sub-rack-1", child);
        var updatedSub = Assert.Single(synced.Nodes, n => n.DeviceId == "sub-rack-1");
        Assert.NotNull(updatedSub.BoundaryPorts);
        Assert.Equal(3, updatedSub.BoundaryPorts!.Count);

        var summary = TopologyHierarchy.FormatSignalSummary([SignalType.Sdi, SignalType.Sdi, SignalType.AudioDante]);
        Assert.Contains("2x HD-SDI", summary);
        Assert.Contains("1x Dante", summary);
    }

    [Fact]
    public void ValidateBoundaries_DetectsMissingAndUnlinkedBoundaryPins()
    {
        var parent = new TopologyLayout(
            Nodes:
            [
                new TopologyNodePosition(
                    "sub-rack-1", 200, 100, TopologyNodeKind.Subsystem, "SALA DE RACK-1",
                    ChildTopologyId: "rack-1",
                    BoundaryPorts:
                    [
                        new BoundaryPortRef("bp-1", "SDI IN 1", RouterPortDirection.Input, SignalType.Sdi),
                        new BoundaryPortRef("bp-missing", "DANTE 1", RouterPortDirection.Output, SignalType.AudioDante)
                    ])
            ],
            Edges: [],
            UpdatedAt: DateTimeOffset.UtcNow,
            Id: "estudio-1",
            Name: "Estudio 1",
            ViewLevel: TopologyViewLevel.Macro);

        var child = new TopologyLayout(
            Nodes:
            [
                new TopologyNodePosition(
                    "op-1", 50, 100, TopologyNodeKind.OffPageConnector, "SDI IN 1",
                    OffPageDirection: RouterPortDirection.Input,
                    LinkedBoundaryPortId: "bp-1",
                    SignalType: SignalType.Sdi),
                new TopologyNodePosition(
                    "op-orphan", 50, 200, TopologyNodeKind.OffPageConnector, "ORPHAN",
                    OffPageDirection: RouterPortDirection.Output,
                    LinkedBoundaryPortId: null,
                    SignalType: SignalType.Ethernet)
            ],
            Edges: [],
            UpdatedAt: DateTimeOffset.UtcNow,
            Id: "rack-1",
            Name: "Sala de Rack-1",
            ParentTopologyId: "estudio-1",
            ViewLevel: TopologyViewLevel.Detail);

        var mismatches = TopologyHierarchy.ValidateBoundaries(
            parent,
            new Dictionary<string, TopologyLayout>(StringComparer.Ordinal) { ["rack-1"] = child });

        Assert.Contains(mismatches, m => m.BoundaryPortId == "bp-missing" && m.SubsystemNodeId == "sub-rack-1");
        Assert.Contains(mismatches, m => m.BoundaryPortId == "op-orphan" && m.SubsystemNodeId == "sub-rack-1");
    }

    [Fact]
    public void SignalPathTracer_RespectsNewBroadcastSignalTypes()
    {
        Assert.True(SignalPathTracer.IsSignalEdge(new TopologyEdge("e1", "a", "b", SignalType: SignalType.AudioAnalog)));
        Assert.True(SignalPathTracer.IsSignalEdge(new TopologyEdge("e2", "a", "b", SignalType: SignalType.AudioAes)));
        Assert.True(SignalPathTracer.IsSignalEdge(new TopologyEdge("e3", "a", "b", SignalType: SignalType.AudioDante)));
        Assert.True(SignalPathTracer.IsSignalEdge(new TopologyEdge("e4", "a", "b", SignalType: SignalType.Hdmi)));
        Assert.True(SignalPathTracer.IsSignalEdge(new TopologyEdge("e5", "a", "b", SignalType: SignalType.Rf)));
        Assert.False(SignalPathTracer.IsSignalEdge(new TopologyEdge("e6", "a", "b", SignalType: SignalType.Ethernet)));

        Assert.False(SignalPathTracer.IsFaultPropagatingEdge(new TopologyEdge("e7", "a", "b", SignalType: SignalType.Ethernet)));
        Assert.False(SignalPathTracer.IsFaultPropagatingEdge(new TopologyEdge("e8", "a", "b", SignalType: SignalType.Control)));
        Assert.True(SignalPathTracer.IsFaultPropagatingEdge(new TopologyEdge("e9", "a", "b", SignalType: SignalType.AudioDante)));
    }

    [Fact]
    public async Task TopologyHierarchyEndpoints_PersistFields_RejectCycles_AndReturnReport()
    {
        await using var factory = new BroadcastApiFactory();
        await factory.InitializeAsync();
        using var client = factory.CreateClient();

        // 1. Create root Macro view.
        var rootReq = new SaveTopologyRequest(
            Nodes:
            [
                new TopologyNodePosition(
                    "sub-rack-1", 200, 120, TopologyNodeKind.Subsystem, "SALA DE RACK-1",
                    ChildTopologyId: "rack-1",
                    BoundaryPorts:
                    [
                        new BoundaryPortRef("bp-1", "HD-SDI IN 1", RouterPortDirection.Input, SignalType.Sdi, WireLabel: "0104-HD"),
                        new BoundaryPortRef("bp-2", "DANTE OUT 1", RouterPortDirection.Output, SignalType.AudioDante, WireLabel: "01-DNT")
                    ])
            ],
            Edges: [],
            Name: "Estudio 1",
            ParentTopologyId: null,
            ViewLevel: TopologyViewLevel.Macro);

        var rootResp = await client.PutAsJsonAsync("/api/topologies/estudio-1", rootReq, JsonOptions);
        Assert.Equal(HttpStatusCode.OK, rootResp.StatusCode);

        // 2. Create child Detail view with equipment metadata and wire labels.
        var childReq = new SaveTopologyRequest(
            Nodes:
            [
                new TopologyNodePosition(
                    "mtx-1", 320, 140, TopologyNodeKind.Device, "MATRIZ 20x20",
                    RackLocation: "R-B1", PatchPanelRef: "P41", Brand: "BLACKMAGIC", Model: "SMARTHUB 20x20"),
                new TopologyNodePosition(
                    "op-in-1", 40, 140, TopologyNodeKind.OffPageConnector, "HD-SDI IN 1",
                    OffPageDirection: RouterPortDirection.Input,
                    OffPageTargetLabel: "DE PLATÓ EST-1",
                    LinkedBoundaryPortId: "bp-1",
                    SignalType: SignalType.Sdi)
            ],
            Edges:
            [
                new TopologyEdge(
                    "e-hd-1", "op-in-1", "mtx-1",
                    Label: "CAM 1",
                    SignalType: SignalType.Sdi,
                    TargetPortIndex: 0,
                    WireLabel: "0104-HD",
                    BusGroupId: "bus-plato-rack")
            ],
            Name: "Sala de Rack-1",
            ParentTopologyId: "estudio-1",
            ViewLevel: TopologyViewLevel.Detail);

        var childResp = await client.PutAsJsonAsync("/api/topologies/rack-1", childReq, JsonOptions);
        Assert.Equal(HttpStatusCode.OK, childResp.StatusCode);

        var savedChild = await childResp.Content.ReadFromJsonAsync<TopologyLayout>(JsonOptions);
        Assert.NotNull(savedChild);
        Assert.Equal("estudio-1", savedChild!.ParentTopologyId);
        Assert.Equal("R-B1", savedChild.Nodes[0].RackLocation);
        Assert.Equal("P41", savedChild.Nodes[0].PatchPanelRef);
        Assert.Equal("BLACKMAGIC", savedChild.Nodes[0].Brand);
        Assert.Equal("SMARTHUB 20x20", savedChild.Nodes[0].Model);
        Assert.Equal("0104-HD", savedChild.Edges[0].WireLabel);
        Assert.Equal("bus-plato-rack", savedChild.Edges[0].BusGroupId);

        // 3. Reject cycle (estudio-1 -> rack-1).
        var cycleResp = await client.PutAsJsonAsync(
            "/api/topologies/estudio-1",
            rootReq with { ParentTopologyId = "rack-1" },
            JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, cycleResp.StatusCode);

        // 4. Reject self-parent.
        var selfCycleResp = await client.PutAsJsonAsync(
            "/api/topologies/rack-1",
            childReq with { ParentTopologyId = "rack-1" },
            JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, selfCycleResp.StatusCode);

        // 5. Fetch hierarchy report for child.
        var childReport = await client.GetFromJsonAsync<TopologyHierarchyReport>("/api/topologies/rack-1/hierarchy", JsonOptions);
        Assert.NotNull(childReport);
        Assert.Equal(2, childReport!.Breadcrumbs.Count);
        Assert.Equal("estudio-1", childReport.Breadcrumbs[0].Id);
        Assert.Equal("rack-1", childReport.Breadcrumbs[1].Id);

        // 6. Fetch hierarchy report for root (checks children & missing bp-2 mismatch).
        var rootReport = await client.GetFromJsonAsync<TopologyHierarchyReport>("/api/topologies/estudio-1/hierarchy", JsonOptions);
        Assert.NotNull(rootReport);
        Assert.Single(rootReport!.Children);
        Assert.Equal("rack-1", rootReport.Children[0].Id);
        Assert.Contains(rootReport.BoundaryMismatches, m => m.BoundaryPortId == "bp-2");
    }

    [Fact]
    public void TopologyEdge_WithBoundaryPortIds_RoundTripsAndLegacyJsonDefaultsToNull()
    {
        var edge = new TopologyEdge(
            "e-bp-1", "sub-a", "sub-b",
            SignalType: SignalType.Sdi,
            SourceBoundaryPortId: "bp-out-1",
            TargetBoundaryPortId: "bp-in-2");

        var json = JsonSerializer.Serialize(edge, JsonOptions);
        var roundTripped = JsonSerializer.Deserialize<TopologyEdge>(json, JsonOptions);
        Assert.NotNull(roundTripped);
        Assert.Equal("bp-out-1", roundTripped!.SourceBoundaryPortId);
        Assert.Equal("bp-in-2", roundTripped.TargetBoundaryPortId);

        const string legacyEdge = """{ "id": "e-legacy", "sourceDeviceId": "a", "targetDeviceId": "b" }""";
        var legacy = JsonSerializer.Deserialize<TopologyEdge>(legacyEdge, JsonOptions);
        Assert.NotNull(legacy);
        Assert.Null(legacy!.SourceBoundaryPortId);
        Assert.Null(legacy.TargetBoundaryPortId);
    }

    [Fact]
    public async Task SaveTopology_WithSyncParentTrue_AutomaticallySyncsParentSubsystemBoundaryPorts()
    {
        await using var factory = new BroadcastApiFactory();
        await factory.InitializeAsync();
        using var client = factory.CreateClient();

        var parentReq = new SaveTopologyRequest(
            Nodes:
            [
                new TopologyNodePosition("sub-rack", 200, 120, TopologyNodeKind.Subsystem, "SALA RACK", ChildTopologyId: "rack-sync", BoundaryPorts: []),
                new TopologyNodePosition("sub-ctrl", 600, 120, TopologyNodeKind.Subsystem, "CONTROL")
            ],
            Edges:
            [
                new TopologyEdge("macro-1", "sub-rack", "sub-ctrl", SignalType: SignalType.Sdi)
            ],
            Name: "Estudio Sync",
            ViewLevel: TopologyViewLevel.Macro);

        var pResp = await client.PutAsJsonAsync("/api/topologies/estudio-sync", parentReq, JsonOptions);
        Assert.Equal(HttpStatusCode.OK, pResp.StatusCode);

        var childReq = new SaveTopologyRequest(
            Nodes:
            [
                new TopologyNodePosition("mtx", 320, 120, TopologyNodeKind.Device, "MATRIZ"),
                new TopologyNodePosition("op-in-1", 40, 80, TopologyNodeKind.OffPageConnector, "CAM 1",
                    OffPageDirection: RouterPortDirection.Input, LinkedBoundaryPortId: "bp-in-1", SignalType: SignalType.Sdi),
                new TopologyNodePosition("op-in-2", 40, 160, TopologyNodeKind.OffPageConnector, "CAM 2",
                    OffPageDirection: RouterPortDirection.Input, LinkedBoundaryPortId: "bp-in-2", SignalType: SignalType.Sdi),
                new TopologyNodePosition("op-out-1", 660, 120, TopologyNodeKind.OffPageConnector, "DANTE OUT",
                    OffPageDirection: RouterPortDirection.Output, LinkedBoundaryPortId: "bp-out-1", SignalType: SignalType.AudioDante)
            ],
            Edges:
            [
                new TopologyEdge("e1", "op-in-1", "mtx", SignalType: SignalType.Sdi, WireLabel: "01-HD")
            ],
            Name: "Sala Rack Sync",
            ParentTopologyId: "estudio-sync",
            ViewLevel: TopologyViewLevel.Detail);

        var cResp = await client.PutAsJsonAsync("/api/topologies/rack-sync?syncParent=true", childReq, JsonOptions);
        Assert.Equal(HttpStatusCode.OK, cResp.StatusCode);

        var refreshedParent = await client.GetFromJsonAsync<TopologyLayout>("/api/topologies/estudio-sync", JsonOptions);
        Assert.NotNull(refreshedParent);
        var sub = Assert.Single(refreshedParent!.Nodes, n => n.DeviceId == "sub-rack");
        Assert.NotNull(sub.BoundaryPorts);
        Assert.Equal(3, sub.BoundaryPorts!.Count);
        Assert.Contains(sub.BoundaryPorts, p => p.Id == "bp-in-1" && p.WireLabel == "01-HD");
        Assert.Contains(sub.BoundaryPorts, p => p.Id == "bp-out-1" && p.SignalType == SignalType.AudioDante);

        var macroEdge = Assert.Single(refreshedParent.Edges, e => e.Id == "macro-1");
        Assert.Contains("Dante", macroEdge.AggregatedSummary ?? string.Empty);

        var report = await client.GetFromJsonAsync<TopologyHierarchyReport>("/api/topologies/estudio-sync/hierarchy", JsonOptions);
        Assert.NotNull(report);
        Assert.Empty(report!.BoundaryMismatches);
    }

    [Fact]
    public void BuildStitchedLayout_PropagatesSignalNameAndLabelsIntoChildSubsystem()
    {
        var parentLayout = new TopologyLayout(
            Id: "default",
            Name: "Estudio",
            ViewLevel: TopologyViewLevel.Detail,
            Nodes:
            [
                new TopologyNodePosition("cam-2", 40, 100, TopologyNodeKind.VirtualSource, "CAM-2"),
                new TopologyNodePosition(
                    "sub-rack", 320, 100, TopologyNodeKind.Subsystem, "RACK-1",
                    ChildTopologyId: "rack-1",
                    BoundaryPorts:
                    [
                        new BoundaryPortRef("bp-in-1", "SDI IN 1", RouterPortDirection.Input, SignalType.Sdi)
                    ])
            ],
            Edges:
            [
                new TopologyEdge(
                    "e-parent", "cam-2", "sub-rack",
                    SignalType: SignalType.Sdi,
                    Level: "Video",
                    TargetBoundaryPortId: "bp-in-1")
            ],
            UpdatedAt: DateTimeOffset.UtcNow);

        var childLayout = new TopologyLayout(
            Id: "rack-1",
            Name: "Rack 1",
            ParentTopologyId: "default",
            ViewLevel: TopologyViewLevel.Detail,
            Nodes:
            [
                new TopologyNodePosition(
                    "opc-in-1", 40, 100, TopologyNodeKind.OffPageConnector, "SDI IN 1",
                    OffPageDirection: RouterPortDirection.Input,
                    LinkedBoundaryPortId: "bp-in-1",
                    SignalType: SignalType.Sdi),
                new TopologyNodePosition("mtx-1", 300, 100, TopologyNodeKind.Device, "MATRIZ")
            ],
            Edges:
            [
                new TopologyEdge(
                    "e-child", "opc-in-1", "mtx-1",
                    TargetPortIndex: 0,
                    SignalType: SignalType.Sdi,
                    Level: "Video")
            ],
            UpdatedAt: DateTimeOffset.UtcNow);

        var stitched = TopologyHierarchy.BuildStitchedLayout(childLayout, [parentLayout, childLayout]);

        var essences = SignalEssenceResolver.ResolveEdgeSignals(
            stitched,
            new Dictionary<string, SignalDeviceState>(StringComparer.Ordinal),
            new Dictionary<(string DeviceId, int PortIndex), SignalEssence>());

        Assert.True(essences.TryGetValue("e-child", out var childEssence));
        Assert.NotNull(childEssence);
        Assert.Equal("CAM-2", childEssence!.SignalName);

        var labels = SignalLabelResolver.ResolveTopologyPortLabels(
            stitched,
            new Dictionary<string, SignalDeviceState>(StringComparer.Ordinal),
            new Dictionary<(string DeviceId, int PortIndex), SignalEssence>(),
            [],
            new Dictionary<string, IReadOnlyList<RouterPort>>(StringComparer.Ordinal)
            {
                ["mtx-1"] = [new RouterPort(0, "IN 1", RouterPortDirection.Input, "Video")]
            });

        Assert.True(labels.TryGetValue("mtx-1", out var mtxLabels));
        var in0 = Assert.Single(mtxLabels!, l => l.Direction == RouterPortDirection.Input && l.PortIndex == 0);
        Assert.Equal("CAM-2", in0.TracedSourceLabel);
    }
}
