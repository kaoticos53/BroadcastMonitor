using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Broadcast.Api.Models;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;
using Broadcast.Drivers.Simulation;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

namespace Broadcast.Tests;

public sealed class PortLabelApiTests : IClassFixture<AuthEnabledApiFactory>
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly AuthEnabledApiFactory _factory;

    public PortLabelApiTests(AuthEnabledApiFactory factory)
    {
        _factory = factory;
    }

    private async Task<string> LoginAsync(HttpClient client, string username, string password)
    {
        var resp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(username, password));
        resp.EnsureSuccessStatusCode();
        var body = await resp.Content.ReadFromJsonAsync<LoginResponse>(JsonOptions);
        return body!.Token;
    }

    [Fact]
    public async Task PortLabels_EnforcesRbac_ValidatesNewlines_SyncsToHardware_EmitsSignalR_AndAppearsInLiveState()
    {
        using var viewerClient = _factory.CreateClient();
        using var operatorClient = _factory.CreateClient();

        var viewerToken = await LoginAsync(viewerClient, "viewer", "viewer-pass");
        var opToken = await LoginAsync(operatorClient, "op", "op-pass");

        viewerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", viewerToken);
        operatorClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", opToken);

        // Register a SimulatedSignalSourceDriver + SimulatedVideohubDriver linked src Out 0 -> vh In 0.
        const string srcId = "src-label-test";
        const string devId = "vh-label-test";
        var now = DateTimeOffset.UtcNow;
        SimulatedSignalSourceDriver? sourceDriver = null;
        using (var scope = _factory.Services.CreateScope())
        {
            var registry = scope.ServiceProvider.GetRequiredService<IDeviceRegistry>();
            var eventBus = scope.ServiceProvider.GetRequiredService<IEventBus>();
            var topoRepo = scope.ServiceProvider.GetRequiredService<ITopologyRepository>();

            sourceDriver = registry.GetDriver(srcId) as SimulatedSignalSourceDriver;
            if (sourceDriver is null)
            {
                sourceDriver = new SimulatedSignalSourceDriver(
                    new Device(
                        srcId,
                        "Fuente Test",
                        "SignalSource",
                        "SimulatedSignalSource",
                        "simulated:0",
                        ConnectionState.Connected,
                        Metadata: new Dictionary<string, string> { ["signalName"] = "ORIG", ["portCount"] = "1" }),
                    eventBus);
                await sourceDriver.StartAsync();
                registry.Register(sourceDriver);
            }

            if (registry.GetDriver(devId) is null)
            {
                var driver = new SimulatedVideohubDriver(
                    new Device(devId, "Label Test VH", "VideoRouter", "SimulatedRouter", "simulated:0", ConnectionState.Connected),
                    eventBus,
                    new SimulatedVideohubOptions
                    {
                        ModelName = "Test 4x4",
                        InputLabels = ["IN 1", "IN 2", "IN 3", "IN 4"],
                        OutputLabels = ["OUT 1", "OUT 2", "OUT 3", "OUT 4"]
                    });
                await driver.StartAsync();
                registry.Register(driver);
            }

            await topoRepo.SaveAsync(new TopologyLayout(
                Nodes:
                [
                    new TopologyNodePosition(srcId, 0, 0, TopologyNodeKind.Device, "Fuente Test"),
                    new TopologyNodePosition(devId, 200, 0, TopologyNodeKind.Device, "Label Test VH")
                ],
                Edges:
                [
                    new TopologyEdge("e-src-vh", srcId, devId, "SDI", SignalType.Sdi, SourcePortIndex: 0, TargetPortIndex: 0, Level: "Video")
                ],
                UpdatedAt: now,
                Id: "default"));
        }

        // Viewer is forbidden from mutating port labels.
        var viewerPut = await viewerClient.PutAsJsonAsync(
            $"/api/devices/{devId}/port-labels",
            new UpsertPortLabelConfigRequest(RouterPortDirection.Input, 0, "CAM 1", PortLabelMode.Fixed, "Video"));
        Assert.Equal(HttpStatusCode.Forbidden, viewerPut.StatusCode);

        // Newline validation returns 400.
        var badPut = await operatorClient.PutAsJsonAsync(
            $"/api/devices/{devId}/port-labels",
            new UpsertPortLabelConfigRequest(RouterPortDirection.Input, 0, "BAD\nLABEL", PortLabelMode.Fixed, "Video"));
        Assert.Equal(HttpStatusCode.BadRequest, badPut.StatusCode);

        // Subscribe to SignalR PortLabelChanged.
        var receivedTcs = new TaskCompletionSource<PortLabelChangedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var hub = new HubConnectionBuilder()
            .WithUrl(_factory.Server.BaseAddress + "hubs/monitoring", opts =>
            {
                opts.Transports = HttpTransportType.LongPolling;
                opts.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler();
                opts.AccessTokenProvider = () => Task.FromResult<string?>(opToken);
            })
            .AddJsonProtocol(p => p.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()))
            .Build();

        hub.On<PortLabelChangedEvent>("PortLabelChanged", evt =>
        {
            if (evt.DeviceId == devId && evt.Config?.PortIndex == 0)
            {
                receivedTcs.TrySetResult(evt);
            }
        });
        await hub.StartAsync();

        // Operator upserts label with SyncToHardware = true.
        var putResp = await operatorClient.PutAsJsonAsync(
            $"/api/devices/{devId}/port-labels",
            new UpsertPortLabelConfigRequest(RouterPortDirection.Input, 0, "CAM STUDIO 1", PortLabelMode.Fixed, "Video", SyncToHardware: true));
        Assert.Equal(HttpStatusCode.OK, putResp.StatusCode);

        var signalREvt = await receivedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("CAM STUDIO 1", signalREvt.Config?.FixedLabel);

        // Verify hardware driver received the label sync.
        var ports = await viewerClient.GetFromJsonAsync<RouterPort[]>($"/api/devices/{devId}/ports", JsonOptions);
        Assert.Contains(ports!, p => p.Direction == RouterPortDirection.Input && p.Index == 0 && p.Label == "CAM STUDIO 1");

        // Verify live-state exposes resolvedPortLabelsByDevice: Output 0 (connected via Input 0) has CAM STUDIO 1, Output 1 (unconnected Input 1) is null.
        var srcRename = await operatorClient.PutAsJsonAsync(
            $"/api/devices/{srcId}/port-labels",
            new UpsertPortLabelConfigRequest(RouterPortDirection.Output, 0, "CAM STUDIO 1", PortLabelMode.Fixed, "Video"));
        Assert.Equal(HttpStatusCode.OK, srcRename.StatusCode);

        var essences = await sourceDriver.GetOutputEssencesAsync();
        Assert.Equal("CAM STUDIO 1", essences[0].SignalName);

        var live = await viewerClient.GetFromJsonAsync<TopologyLiveStateDto>("/api/topology/live-state", JsonOptions);
        Assert.NotNull(live?.ResolvedPortLabelsByDevice);
        Assert.True(live.ResolvedPortLabelsByDevice.TryGetValue(devId, out var devLabels));
        var out0 = devLabels.Single(p => p.Direction == RouterPortDirection.Output && p.PortIndex == 0 && p.Level == "Video");
        var out1 = devLabels.Single(p => p.Direction == RouterPortDirection.Output && p.PortIndex == 1 && p.Level == "Video");
        Assert.Equal("CAM STUDIO 1", out0.TracedSourceLabel);
        Assert.Null(out1.TracedSourceLabel);

        // Delete enforces RBAC (Viewer 403, Operator 204).
        var viewerDel = await viewerClient.DeleteAsync($"/api/devices/{devId}/port-labels?direction=Input&portIndex=0&level=Video");
        Assert.Equal(HttpStatusCode.Forbidden, viewerDel.StatusCode);

        var opDel = await operatorClient.DeleteAsync($"/api/devices/{devId}/port-labels?direction=Input&portIndex=0&level=Video");
        Assert.Equal(HttpStatusCode.NoContent, opDel.StatusCode);
    }

    [Fact]
    public async Task ManageDevices_SimulatedSignalSource_CreateEditDelete_SyncsSignalNameAndLiveState()
    {
        using var adminClient = _factory.CreateClient();
        var adminToken = await LoginAsync(adminClient, "admin", "admin-pass");
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        const string srcId = "managed-cam-1";

        // Create via Manage Devices (/api/config/devices).
        var createResp = await adminClient.PostAsJsonAsync(
            "/api/config/devices",
            new DeviceConfigurationRequest(
                Id: srcId,
                Name: "Cámara Estudio 1",
                DriverType: "SimulatedSignalSource",
                Host: "simulated",
                Port: 0,
                Enabled: true,
                ProfilePath: null,
                SettingsJson: "{\"signalName\":\"CAM 1\",\"videoFormat\":\"1080p50\",\"mediaLabel\":\"3G-SDI\",\"portCount\":\"1\"}",
                BlueprintId: "virtual-signal-source"));
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);

        var live1 = await adminClient.GetFromJsonAsync<TopologyLiveStateDto>("/api/topology/live-state", JsonOptions);
        Assert.NotNull(live1?.SignalEssencesByDevice);
        Assert.True(live1.SignalEssencesByDevice.TryGetValue(srcId, out var ess1));
        Assert.Equal("CAM 1", ess1[0].SignalName);

        var labels1 = await adminClient.GetFromJsonAsync<PortLabelConfig[]>($"/api/devices/{srcId}/port-labels", JsonOptions);
        Assert.Contains(labels1!, l => l.Direction == RouterPortDirection.Output && l.PortIndex == 0 && l.FixedLabel == "CAM 1");

        // Edit signalName and display name via Manage Devices (PUT).
        var updateResp = await adminClient.PutAsJsonAsync(
            $"/api/config/devices/{srcId}",
            new DeviceConfigurationRequest(
                Id: srcId,
                Name: "Generador Barras",
                DriverType: "SimulatedSignalSource",
                Host: "simulated",
                Port: 0,
                Enabled: true,
                ProfilePath: null,
                SettingsJson: "{\"signalName\":\"BARRAS EBU\",\"videoFormat\":\"2160p50\",\"mediaLabel\":\"3G-SDI\",\"portCount\":\"1\"}",
                BlueprintId: "virtual-signal-source"));
        Assert.Equal(HttpStatusCode.OK, updateResp.StatusCode);

        var live2 = await adminClient.GetFromJsonAsync<TopologyLiveStateDto>("/api/topology/live-state", JsonOptions);
        Assert.NotNull(live2?.SignalEssencesByDevice);
        Assert.True(live2.SignalEssencesByDevice.TryGetValue(srcId, out var ess2));
        Assert.Equal("BARRAS EBU", ess2[0].SignalName);
        Assert.Equal("2160p50", ess2[0].VideoFormat);

        var labels2 = await adminClient.GetFromJsonAsync<PortLabelConfig[]>($"/api/devices/{srcId}/port-labels", JsonOptions);
        Assert.Contains(labels2!, l => l.Direction == RouterPortDirection.Output && l.PortIndex == 0 && l.FixedLabel == "BARRAS EBU");

        // Delete removes config and cleans up stale port labels.
        var deleteResp = await adminClient.DeleteAsync($"/api/config/devices/{srcId}");
        Assert.Equal(HttpStatusCode.NoContent, deleteResp.StatusCode);

        var labelsAfterDelete = await adminClient.GetFromJsonAsync<PortLabelConfig[]>($"/api/devices/{srcId}/port-labels", JsonOptions);
        Assert.Empty(labelsAfterDelete!);
    }
}
