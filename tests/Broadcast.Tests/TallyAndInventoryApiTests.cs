using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Broadcast.Api.Hubs;
using Broadcast.Api.Models;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Core;
using Broadcast.Drivers.TslUmd;
using Broadcast.Drivers.Videohub;
using Broadcast.Tests.Fakes;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

namespace Broadcast.Tests;

public sealed class TallyAndInventoryApiTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task TallyEndpoints_GetAndSendUmd_WorksViaITallyDisplay_AndRejectsNonTallyDevice()
    {
        await using var factory = new BroadcastApiFactory();
        await factory.InitializeAsync();
        using var client = factory.CreateClient();

        var registry = factory.Services.GetRequiredService<IDeviceRegistry>();
        var eventBus = factory.Services.GetRequiredService<IEventBus>();

        await using var tslTransport = new FakeTransport();
        var tslDevice = new Device("tsl-api-1", "Studio Tally", "TallyDisplay", "TslUmd", "127.0.0.1:40001");
        await using var tslDriver = new TslUmdDriver(tslDevice, tslTransport, eventBus);
        await tslDriver.StartAsync();
        registry.Register(tslDriver);

        await using var vhTransport = new FakeTransport();
        var vhDevice = new Device("vh-not-tally", "Studio Router", "VideoRouter", "Videohub", "127.0.0.1:9990");
        await using var vhDriver = new VideohubDriver(vhDevice, vhTransport, eventBus);
        registry.Register(vhDriver);

        // Initial GET returns empty list.
        var initial = await client.GetFromJsonAsync<List<UmdUpdate>>("/api/devices/tsl-api-1/tallies", JsonOptions);
        Assert.NotNull(initial);
        Assert.Empty(initial!);

        // POST sends encoded TSL frame and returns UmdUpdate.
        var sendRequest = new SendUmdRequest(
            Index: 3,
            Text: "CAM 3",
            LeftTally: TallyState.Red,
            RightTally: TallyState.Green,
            TextTally: TallyState.Amber,
            Screen: 0);

        var postResponse = await client.PostAsJsonAsync("/api/devices/tsl-api-1/tallies", sendRequest, JsonOptions);
        Assert.Equal(HttpStatusCode.OK, postResponse.StatusCode);

        var sent = await postResponse.Content.ReadFromJsonAsync<UmdUpdate>(JsonOptions);
        Assert.NotNull(sent);
        Assert.Equal(3, sent!.Index);
        Assert.Equal("CAM 3", sent.Text);
        Assert.Equal(TallyState.Red, sent.LeftTally);
        Assert.Equal(TallyState.Green, sent.RightTally);
        Assert.Equal(TallyState.Amber, sent.TextTally);
        Assert.Equal(0, sent.Screen);
        Assert.NotEmpty(tslTransport.SentPayloads);

        // Subsequent GET returns the updated display.
        var afterSend = await client.GetFromJsonAsync<List<UmdUpdate>>("/api/devices/tsl-api-1/tallies", JsonOptions);
        Assert.NotNull(afterSend);
        Assert.Single(afterSend!);
        Assert.Equal(3, afterSend![0].Index);
        Assert.Equal("CAM 3", afterSend[0].Text);

        // Validation: negative Index or Screen -> 400.
        var badIndex = await client.PostAsJsonAsync(
            "/api/devices/tsl-api-1/tallies",
            new SendUmdRequest(Index: -1, Text: "BAD"),
            JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, badIndex.StatusCode);

        var badScreen = await client.PostAsJsonAsync(
            "/api/devices/tsl-api-1/tallies",
            new SendUmdRequest(Index: 0, Text: "BAD", Screen: -2),
            JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, badScreen.StatusCode);

        // Non-tally device -> 400.
        var nonTallyGet = await client.GetAsync("/api/devices/vh-not-tally/tallies");
        Assert.Equal(HttpStatusCode.BadRequest, nonTallyGet.StatusCode);

        var nonTallyPost = await client.PostAsJsonAsync(
            "/api/devices/vh-not-tally/tallies",
            sendRequest,
            JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, nonTallyPost.StatusCode);

        // Unknown device -> 404.
        var missingGet = await client.GetAsync("/api/devices/does-not-exist/tallies");
        Assert.Equal(HttpStatusCode.NotFound, missingGet.StatusCode);

        var missingPost = await client.PostAsJsonAsync(
            "/api/devices/does-not-exist/tallies",
            sendRequest,
            JsonOptions);
        Assert.Equal(HttpStatusCode.NotFound, missingPost.StatusCode);
    }

    [Fact]
    public async Task MonitoringHub_BroadcastsTallyChangedAndRouterInventoryChanged()
    {
        await using var factory = new BroadcastApiFactory();
        await factory.InitializeAsync();
        using var _ = factory.CreateClient();

        var hubUrl = new Uri(factory.Server.BaseAddress, "/hubs/monitoring");
        await using var connection = new HubConnectionBuilder()
            .WithUrl(hubUrl, options =>
            {
                options.Transports = HttpTransportType.LongPolling;
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
            })
            .AddJsonProtocol(options =>
            {
                options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter());
            })
            .Build();

        var tallyTcs = new TaskCompletionSource<TallyChangedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        var inventoryTcs = new TaskCompletionSource<RouterInventoryChangedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);

        connection.On<TallyChangedEvent>(MonitoringHubEvents.TallyChanged, e => tallyTcs.TrySetResult(e));
        connection.On<RouterInventoryChangedEvent>(MonitoringHubEvents.RouterInventoryChanged, e => inventoryTcs.TrySetResult(e));

        await connection.StartAsync();

        var eventBus = factory.Services.GetRequiredService<IEventBus>();
        var now = DateTimeOffset.UtcNow;

        var umd = new UmdUpdate(Index: 7, Text: "PGM", LeftTally: TallyState.Red, RightTally: TallyState.Off, TextTally: TallyState.Red, Screen: 1);
        var ports = new List<RouterPort>
        {
            new(0, "CAM 1", RouterPortDirection.Input, "Video"),
            new(0, "MV 1", RouterPortDirection.Output, "Video")
        };

        await eventBus.PublishAsync(new TallyChangedEvent("tsl-hub-1", umd, now));
        await eventBus.PublishAsync(new RouterInventoryChangedEvent("nmos-hub-1", ports, now));

        await Task.WhenAll(tallyTcs.Task, inventoryTcs.Task).WaitAsync(TimeSpan.FromSeconds(5));

        var tallyEvent = await tallyTcs.Task;
        Assert.Equal("tsl-hub-1", tallyEvent.DeviceId);
        Assert.Equal(7, tallyEvent.Update.Index);
        Assert.Equal("PGM", tallyEvent.Update.Text);
        Assert.Equal(TallyState.Red, tallyEvent.Update.LeftTally);
        Assert.Equal(1, tallyEvent.Update.Screen);

        var inventoryEvent = await inventoryTcs.Task;
        Assert.Equal("nmos-hub-1", inventoryEvent.DeviceId);
        Assert.Equal(2, inventoryEvent.Ports.Count);
        Assert.Equal("CAM 1", inventoryEvent.Ports[0].Label);
        Assert.Equal("MV 1", inventoryEvent.Ports[1].Label);
    }
}
