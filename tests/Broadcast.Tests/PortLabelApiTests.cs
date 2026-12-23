using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Broadcast.Api.Models;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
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

        // Register a SimulatedVideohubDriver so we can verify SyncToHardware via IRouterConfigurationControl.
        const string devId = "vh-label-test";
        using (var scope = _factory.Services.CreateScope())
        {
            var registry = scope.ServiceProvider.GetRequiredService<IDeviceRegistry>();
            var eventBus = scope.ServiceProvider.GetRequiredService<IEventBus>();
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

        // Verify live-state exposes resolvedPortLabelsByDevice with upstream trace on Output 0 (routed from Input 0).
        var live = await viewerClient.GetFromJsonAsync<TopologyLiveStateDto>("/api/topology/live-state", JsonOptions);
        Assert.NotNull(live?.ResolvedPortLabelsByDevice);
        Assert.True(live.ResolvedPortLabelsByDevice.TryGetValue(devId, out var devLabels));
        var out0 = devLabels.Single(p => p.Direction == RouterPortDirection.Output && p.PortIndex == 0 && p.Level == "Video");
        Assert.Equal("CAM STUDIO 1", out0.TracedSourceLabel);

        // Delete enforces RBAC (Viewer 403, Operator 204).
        var viewerDel = await viewerClient.DeleteAsync($"/api/devices/{devId}/port-labels?direction=Input&portIndex=0&level=Video");
        Assert.Equal(HttpStatusCode.Forbidden, viewerDel.StatusCode);

        var opDel = await operatorClient.DeleteAsync($"/api/devices/{devId}/port-labels?direction=Input&portIndex=0&level=Video");
        Assert.Equal(HttpStatusCode.NoContent, opDel.StatusCode);
    }
}
