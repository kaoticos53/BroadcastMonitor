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
using Microsoft.Extensions.DependencyInjection;

namespace Broadcast.Tests;

public sealed class PortTelemetryEndpointTests : IClassFixture<AuthEnabledApiFactory>
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly AuthEnabledApiFactory _factory;

    public PortTelemetryEndpointTests(AuthEnabledApiFactory factory)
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
    public async Task GetPortTelemetry_ReturnsSnapshotWithInheritedMetrics_AndValidatesQuery()
    {
        using var client = _factory.CreateClient();
        var token = await LoginAsync(client, "viewer", "viewer-pass");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        const string srcId = "sig-probe-src";
        const string routerId = "sig-probe-vh";
        const string topoId = "sig-probe-topo";
        var now = DateTimeOffset.UtcNow;

        using (var scope = _factory.Services.CreateScope())
        {
            var registry = scope.ServiceProvider.GetRequiredService<IDeviceRegistry>();
            var eventBus = scope.ServiceProvider.GetRequiredService<IEventBus>();
            var stateStore = scope.ServiceProvider.GetRequiredService<IMonitoringStateStore>();
            var topoRepo = scope.ServiceProvider.GetRequiredService<ITopologyRepository>();
            var labelRepo = scope.ServiceProvider.GetRequiredService<IPortLabelRepository>();

            if (registry.GetDriver(routerId) is null)
            {
                var vh = new SimulatedVideohubDriver(
                    new Device(routerId, "Probe Test VH", "VideoRouter", "SimulatedRouter", "simulated:0", ConnectionState.Connected),
                    eventBus,
                    new SimulatedVideohubOptions
                    {
                        ModelName = "Test 4x4",
                        InputLabels = ["IN 1", "IN 2", "IN 3", "IN 4"],
                        OutputLabels = ["OUT 1", "OUT 2", "OUT 3", "OUT 4"]
                    });
                await vh.StartAsync();
                registry.Register(vh);
            }

            stateStore.Apply(new ParameterChangedEvent(
                srcId,
                new Parameter(
                    srcId,
                    "optical_rx_power.1",
                    "Optical RX Power [1]",
                    -5.4,
                    now,
                    "dBm",
                    IsValid: true,
                    PortIndex: 0,
                    PortDirection: RouterPortDirection.Output,
                    Category: "Optical"),
                now));

            await labelRepo.UpsertAsync(new PortLabelConfig(srcId, RouterPortDirection.Output, "Video", 0, "CAM A", PortLabelMode.Fixed, now));
            await topoRepo.SaveAsync(topoId, new TopologyLayout(
                Nodes:
                [
                    new TopologyNodePosition(srcId, 0, 0, TopologyNodeKind.Device, "Probe Source"),
                    new TopologyNodePosition(routerId, 200, 0, TopologyNodeKind.Device, "Probe VH")
                ],
                Edges:
                [
                    new TopologyEdge("e1", srcId, routerId, "OPT", SignalType.Sdi, SourcePortIndex: 0, TargetPortIndex: 0, Level: "Video")
                ],
                UpdatedAt: now,
                Id: topoId,
                Name: "Probe Topo"));
        }

        // Validation errors.
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"/api/topology/{topoId}/port-telemetry")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"/api/topology/{topoId}/port-telemetry?nodeId={routerId}&portIndex=-1")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"/api/topology/{topoId}/port-telemetry?nodeId={routerId}&portIndex=0&direction=sideways")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/topology/missing-topo/port-telemetry?nodeId={routerId}&portIndex=0&direction=out")).StatusCode);

        // Valid request on Router Output 0 (routed from Input 0 <- srcId Output 0).
        var resp = await client.GetAsync($"/api/topology/{topoId}/port-telemetry?nodeId={routerId}&portIndex=0&direction=out&level=Video");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        var snapshot = await resp.Content.ReadFromJsonAsync<PortTechnicalSnapshot>(JsonOptions);
        Assert.NotNull(snapshot);
        Assert.Equal("CAM A", snapshot.Label?.TracedSourceLabel);
        Assert.Equal(PortHardwareStatus.Bnc, snapshot.HardwareStatus);
        var optMetric = Assert.Single(snapshot.Metrics, m => m.Id == "optical_rx_power.1");
        Assert.True(optMetric.IsInheritedFromUpstream);
        Assert.Equal(srcId, optMetric.SourceDeviceId);
        Assert.Equal("-5.4", optMetric.ValueText);
        Assert.Equal("dBm", optMetric.Unit);
    }
}
