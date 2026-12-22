using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Broadcast.Api.Hubs;
using Broadcast.Api.Models;
using Broadcast.Api.Services;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Core;
using Broadcast.Drivers.Simulation;
using Broadcast.Infrastructure.Messaging;
using Broadcast.Infrastructure.Runtime;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Broadcast.Tests;

public sealed class VirtualHardwareSurfacesTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private sealed class FakeTallyDisplayDriver(Device device) : IDeviceDriver, ITallyDisplay
    {
        private readonly object _lock = new();
        private readonly List<UmdUpdate> _received = new();

        public Device Device { get; } = device;
        public ConnectionState ConnectionState => ConnectionState.Connected;

        public IReadOnlyList<UmdUpdate> Received
        {
            get
            {
                lock (_lock)
                {
                    return _received.ToArray();
                }
            }
        }

        public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        public Task<CommandResult> ExecuteCommandAsync(Command command, CancellationToken cancellationToken = default) =>
            Task.FromResult(new CommandResult(command.Id, true));

        public Task<IReadOnlyList<UmdUpdate>> GetDisplaysAsync(CancellationToken cancellationToken = default)
        {
            lock (_lock)
            {
                return Task.FromResult<IReadOnlyList<UmdUpdate>>(_received.ToArray());
            }
        }

        public Task SendUmdAsync(UmdUpdate update, CancellationToken cancellationToken = default)
        {
            lock (_lock)
            {
                _received.Add(update);
            }
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task SimulatedSwitcherDriver_SatisfiesIsp_AndExecutesPreviewProgramCut()
    {
        var eventBus = new InMemoryEventBus();
        var device = new Device("sw-1", "Virtual Mixer", "VisionMixer", "Simulated", "simulated:0");
        await using var driver = new SimulatedSwitcherDriver(device, eventBus);

        // Strict ISP assertions
        IDeviceDriver asDriver = driver;
        Assert.IsAssignableFrom<IDeviceDriver>(asDriver);
        Assert.IsAssignableFrom<ISwitcherControl>(asDriver);
        Assert.False(asDriver is IRouterControl);
        Assert.False(asDriver is IRouterLockControl);
        Assert.False(asDriver is ITallyDisplay);
        Assert.Equal(["SwitcherControl"], InMemoryDeviceRegistry.ResolveCapabilities(driver));

        var events = new List<SwitcherStateChangedEvent>();
        using var subCts = new CancellationTokenSource();
        var readTask = Task.Run(async () =>
        {
            await foreach (var ev in eventBus.SubscribeAsync<SwitcherStateChangedEvent>(subCts.Token))
            {
                lock (events) events.Add(ev);
            }
        });

        await Task.Delay(50);
        await driver.StartAsync();
        Assert.Equal(ConnectionState.Connected, driver.ConnectionState);

        var initial = await driver.GetStateAsync();
        Assert.Equal(0, initial.ProgramSourceIndex);
        Assert.Equal(1, initial.PreviewSourceIndex);
        Assert.Equal(8, initial.Sources.Count);

        var afterPreview = await driver.SelectPreviewAsync(2);
        Assert.Equal(0, afterPreview.ProgramSourceIndex);
        Assert.Equal(2, afterPreview.PreviewSourceIndex);

        var afterCut = await driver.CutAsync();
        Assert.Equal(2, afterCut.ProgramSourceIndex);
        Assert.Equal(0, afterCut.PreviewSourceIndex);
        Assert.Equal(SwitcherTransitionType.Cut, afterCut.LastTransition);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => driver.SelectPreviewAsync(99));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => driver.SelectProgramAsync(-1));

        await Task.Delay(100);
        subCts.Cancel();
        try { await readTask; } catch (OperationCanceledException) { }

        lock (events)
        {
            Assert.True(events.Count >= 3);
        }
    }

    [Fact]
    public async Task SwitcherTallyBridgeService_UpdatesLinkedTallyDisplayOnSwitcherEvents()
    {
        var eventBus = new InMemoryEventBus();
        var registry = new InMemoryDeviceRegistry();

        var mvDevice = new Device("mv-1", "Multiviewer", "TallyDisplay", "TslUmd", "127.0.0.1:40001");
        await using var mvDriver = new FakeTallyDisplayDriver(mvDevice);
        registry.Register(mvDriver);

        var switcherDevice = new Device(
            "sw-linked",
            "Linked Mixer",
            "VisionMixer",
            "Simulated",
            "simulated:0",
            Metadata: new Dictionary<string, string>
            {
                ["linkedTallyDeviceId"] = "mv-1",
                ["tallyScreen"] = "0"
            });
        await using var switcher = new SimulatedSwitcherDriver(switcherDevice, eventBus);
        registry.Register(switcher);

        var bridge = new SwitcherTallyBridgeService(
            eventBus,
            registry,
            NullLogger<SwitcherTallyBridgeService>.Instance);

        await bridge.StartAsync(CancellationToken.None);
        try
        {
            await switcher.StartAsync();
            await switcher.SelectPreviewAsync(2);
            await switcher.CutAsync(); // PGM = 2, PVW = 0

            // Wait for async event delivery
            var deadline = DateTimeOffset.UtcNow.AddSeconds(3);
            while (DateTimeOffset.UtcNow < deadline)
            {
                var snapshot = mvDriver.Received;
                var latestByIdx = snapshot
                    .GroupBy(u => u.Index)
                    .ToDictionary(g => g.Key, g => g.Last());

                if (latestByIdx.TryGetValue(2, out var pgm) && pgm.LeftTally == TallyState.Red &&
                    latestByIdx.TryGetValue(0, out var pvw) && pvw.LeftTally == TallyState.Green &&
                    latestByIdx.TryGetValue(1, out var off) && off.LeftTally == TallyState.Off)
                {
                    break;
                }

                await Task.Delay(25);
            }

            var finalByIdx = mvDriver.Received
                .GroupBy(u => u.Index)
                .ToDictionary(g => g.Key, g => g.Last());

            Assert.Equal(TallyState.Red, finalByIdx[2].LeftTally);
            Assert.Equal(TallyState.Green, finalByIdx[0].LeftTally);
            Assert.Equal(TallyState.Off, finalByIdx[1].LeftTally);
        }
        finally
        {
            await bridge.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task SwitcherEndpoints_SupportOperations_SignalR_Audit_AndRbac()
    {
        await using var factory = new BroadcastApiFactory(enableSimulation: true);
        await factory.InitializeAsync();
        using var client = factory.CreateClient();

        var receivedTcs = new TaskCompletionSource<SwitcherStateChangedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var hub = new HubConnectionBuilder()
            .WithUrl(new Uri(client.BaseAddress!, "/hubs/monitoring"), options =>
            {
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
            })
            .AddJsonProtocol(options =>
            {
                options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter());
            })
            .Build();

        hub.On<SwitcherStateChangedEvent>(MonitoringHubEvents.SwitcherStateChanged, ev =>
        {
            if (ev.DeviceId == "sw-api-1" && ev.State.ProgramSourceIndex == 3)
            {
                receivedTcs.TrySetResult(ev);
            }
        });
        await hub.StartAsync();

        // Register SimulatedSwitcher via dynamic DriverFactory
        var createRes = await client.PostAsJsonAsync(
            "/api/config/devices",
            new DeviceConfigurationRequest(
                Id: "sw-api-1",
                Name: "Studio Mixer 1",
                DriverType: "SimulatedSwitcher",
                Host: "simulated",
                Port: 0,
                Enabled: true),
            JsonOptions);
        Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);

        // Unknown / non-switcher checks
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/devices/no-such-sw/switcher")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/devices/sim-router-1/switcher")).StatusCode);

        // Valid operations
        var initial = await client.GetFromJsonAsync<SwitcherState>("/api/devices/sw-api-1/switcher", JsonOptions);
        Assert.NotNull(initial);
        Assert.Equal(0, initial!.ProgramSourceIndex);

        var pvwRes = await client.PostAsJsonAsync("/api/devices/sw-api-1/switcher/preview", new SelectSwitcherSourceRequest(3), JsonOptions);
        Assert.Equal(HttpStatusCode.OK, pvwRes.StatusCode);

        var badPvw = await client.PostAsJsonAsync("/api/devices/sw-api-1/switcher/preview", new SelectSwitcherSourceRequest(99), JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, badPvw.StatusCode);

        var cutRes = await client.PostAsync("/api/devices/sw-api-1/switcher/cut", null);
        Assert.Equal(HttpStatusCode.OK, cutRes.StatusCode);
        var afterCut = await cutRes.Content.ReadFromJsonAsync<SwitcherState>(JsonOptions);
        Assert.NotNull(afterCut);
        Assert.Equal(3, afterCut!.ProgramSourceIndex);

        var signalREvent = await receivedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(3, signalREvent.State.ProgramSourceIndex);

        // Audit check
        var audit = await client.GetFromJsonAsync<List<AuditLogEntry>>("/api/audit?action=SWITCHER_CUT", JsonOptions);
        Assert.NotNull(audit);
        Assert.Contains(audit!, a => a.TargetId == "sw-api-1" && a.Succeeded);

        // RBAC check
        await using var authFactory = new AuthEnabledApiFactory();
        await authFactory.InitializeAsync();
        using var authClient = authFactory.CreateClient();

        var adminToken = (await (await authClient.PostAsJsonAsync("/api/auth/login", new LoginRequest("admin", "admin-pass"), JsonOptions))
            .Content.ReadFromJsonAsync<LoginResponse>(JsonOptions))!.Token;
        var viewerToken = (await (await authClient.PostAsJsonAsync("/api/auth/login", new LoginRequest("viewer", "viewer-pass"), JsonOptions))
            .Content.ReadFromJsonAsync<LoginResponse>(JsonOptions))!.Token;
        var opToken = (await (await authClient.PostAsJsonAsync("/api/auth/login", new LoginRequest("op", "op-pass"), JsonOptions))
            .Content.ReadFromJsonAsync<LoginResponse>(JsonOptions))!.Token;

        authClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var setupRes = await authClient.PostAsJsonAsync(
            "/api/config/devices",
            new DeviceConfigurationRequest("sw-rbac", "RBAC Mixer", "SimulatedSwitcher", "simulated", 0, true),
            JsonOptions);
        Assert.Equal(HttpStatusCode.Created, setupRes.StatusCode);

        authClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", viewerToken);
        Assert.Equal(HttpStatusCode.OK, (await authClient.GetAsync("/api/devices/sw-rbac/switcher")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await authClient.PostAsJsonAsync("/api/devices/sw-rbac/switcher/preview", new SelectSwitcherSourceRequest(2), JsonOptions)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await authClient.PostAsync("/api/devices/sw-rbac/switcher/cut", null)).StatusCode);

        authClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", opToken);
        Assert.Equal(HttpStatusCode.OK, (await authClient.PostAsJsonAsync("/api/devices/sw-rbac/switcher/preview", new SelectSwitcherSourceRequest(2), JsonOptions)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await authClient.PostAsync("/api/devices/sw-rbac/switcher/cut", null)).StatusCode);
    }
}
