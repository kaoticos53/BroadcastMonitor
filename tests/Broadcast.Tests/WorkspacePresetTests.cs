using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Broadcast.Api.Models;
using Broadcast.Core;

namespace Broadcast.Tests;

public sealed class WorkspacePresetTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task WorkspacePresets_SaveResetLoadAndExportImport_RoundTripFullPlant()
    {
        await using var factory = new BroadcastApiFactory();
        await factory.InitializeAsync();
        using var client = factory.CreateClient();

        // 1. Seed device, hierarchical topologies, port label, salvo, and automation rule.
        var devResp = await client.PostAsJsonAsync(
            "/api/config/devices",
            new DeviceConfigurationRequest(
                Id: "cam-test-1",
                Name: "CAM TEST 1",
                DriverType: "SimulatedSignalSource",
                Host: "local",
                Port: 0,
                Enabled: true,
                SettingsJson: """{"signalName":"CAM-1","videoFormat":"1080p50"}"""),
            JsonOptions);
        Assert.Equal(HttpStatusCode.Created, devResp.StatusCode);

        var parentTopo = new SaveTopologyRequest(
            Nodes:
            [
                new TopologyNodePosition("sub-rack-1", 120, 120, TopologyNodeKind.Subsystem, "RACK 1", ChildTopologyId: "rack-1")
            ],
            Edges: [],
            Name: "Estudio 1",
            ViewLevel: TopologyViewLevel.Macro);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/topologies/estudio-1", parentTopo, JsonOptions)).StatusCode);

        var childTopo = new SaveTopologyRequest(
            Nodes:
            [
                new TopologyNodePosition("cam-test-1", 260, 140, TopologyNodeKind.Device, "CAM TEST 1", RackLocation: "R-A1")
            ],
            Edges: [],
            Name: "Sala Rack 1",
            ParentTopologyId: "estudio-1",
            ViewLevel: TopologyViewLevel.Detail);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/topologies/rack-1", childTopo, JsonOptions)).StatusCode);

        var salvoResp = await client.PostAsJsonAsync(
            "/api/salvos",
            new UpsertSalvoRequest("salvo-1", "PGM Cut", [new SalvoEntry("mtx-1", 0, 1, "Video")]),
            JsonOptions);
        Assert.Equal(HttpStatusCode.Created, salvoResp.StatusCode);

        var ruleResp = await client.PostAsJsonAsync(
            "/api/automation/rules",
            new UpsertAutomationRuleRequest(
                Id: "rule-1",
                Name: "Failover",
                Enabled: true,
                SourceDeviceId: "cam-test-1",
                TriggerKind: AutomationTriggerKind.SignalLos,
                AlarmCode: null,
                ParameterId: null,
                ComparisonOperator: null,
                ThresholdValue: null,
                PortIndex: 0,
                HoldOffSeconds: 2,
                CooldownSeconds: 10,
                Actions: [new AutomationActionSpec(AutomationActionKind.ExecuteSalvo, SalvoId: "salvo-1")]),
            JsonOptions);
        Assert.Equal(HttpStatusCode.Created, ruleResp.StatusCode);

        // 2. Save workspace preset.
        var saveResp = await client.PostAsJsonAsync(
            "/api/workspaces",
            new SaveWorkspacePresetRequest(null, "Estudio 1 Prod", "Configuracion completa"),
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, saveResp.StatusCode);
        var summary = await saveResp.Content.ReadFromJsonAsync<PlantPresetSummary>(JsonOptions);
        Assert.NotNull(summary);
        Assert.Equal("estudio-1-prod", summary!.Id);
        Assert.Equal(1, summary.DeviceCount);
        Assert.True(summary.TopologyCount >= 2);
        Assert.Equal(1, summary.SalvoCount);
        Assert.Equal(1, summary.RuleCount);

        // 3. Export bundle before reset.
        var exported = await client.GetFromJsonAsync<PlantConfigurationBundle>("/api/workspaces/current/export", JsonOptions);
        Assert.NotNull(exported);
        Assert.Single(exported!.Devices);

        // 4. Reset to empty workspace.
        var resetResp = await client.PostAsync("/api/workspaces/new-empty", null);
        Assert.Equal(HttpStatusCode.OK, resetResp.StatusCode);

        var configsAfterReset = await client.GetFromJsonAsync<DeviceConfiguration[]>("/api/config/devices", JsonOptions);
        Assert.Empty(configsAfterReset!);
        var toposAfterReset = await client.GetFromJsonAsync<TopologySummary[]>("/api/topologies", JsonOptions);
        Assert.Single(toposAfterReset!); // only 'default'
        var salvosAfterReset = await client.GetFromJsonAsync<RoutingSalvo[]>("/api/salvos", JsonOptions);
        Assert.Empty(salvosAfterReset!);

        // 5. Load saved preset and confirm full restoration.
        var loadResp = await client.PostAsync($"/api/workspaces/{summary.Id}/load", null);
        Assert.Equal(HttpStatusCode.OK, loadResp.StatusCode);
        var loadedResult = await loadResp.Content.ReadFromJsonAsync<PlantPresetApplyResult>(JsonOptions);
        Assert.NotNull(loadedResult);
        Assert.Equal(1, loadedResult!.DevicesApplied);
        Assert.Equal(1, loadedResult.SalvosApplied);
        Assert.Equal(1, loadedResult.RulesApplied);

        var restoredRack = await client.GetFromJsonAsync<TopologyLayout>("/api/topologies/rack-1", JsonOptions);
        Assert.NotNull(restoredRack);
        Assert.Equal("estudio-1", restoredRack!.ParentTopologyId);
        Assert.Equal("R-A1", restoredRack.Nodes[0].RackLocation);

        // 6. Delete preset.
        var delResp = await client.DeleteAsync($"/api/workspaces/{summary.Id}");
        Assert.Equal(HttpStatusCode.NoContent, delResp.StatusCode);
    }
}
