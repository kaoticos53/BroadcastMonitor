using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Broadcast.Api.Models;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Core;
using Broadcast.Drivers.Nmos;
using Broadcast.Drivers.Swp08;
using Broadcast.Drivers.Videohub;
using Broadcast.Infrastructure.Messaging;
using Broadcast.Simulators;
using Broadcast.Simulators.Profiles;
using Broadcast.Tests.Fakes;
using Broadcast.Transports;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

namespace Broadcast.Tests;

public sealed class VideohubConfigurationTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private static Device CreateDevice(string id = "vh-cfg-1", string endpoint = "127.0.0.1:9990") =>
        new(id, "Videohub Config Test", "VideoRouter", "Videohub", endpoint);

    [Fact]
    public async Task Driver_SegregatesCapabilities_Properly()
    {
        using var bus = new InMemoryEventBus();
        await using var transport = new FakeTransport();
        IDeviceDriver vhDriver = new VideohubDriver(CreateDevice(), transport, bus);

        Assert.IsAssignableFrom<IDeviceDriver>(vhDriver);
        Assert.IsAssignableFrom<IRouterControl>(vhDriver);
        Assert.IsAssignableFrom<IRouterLockControl>(vhDriver);
        Assert.IsAssignableFrom<IRouterConfigurationControl>(vhDriver);
        Assert.IsAssignableFrom<ITelemetryProvider>(vhDriver);
        Assert.False(vhDriver is IAlarmSource);
        Assert.False(vhDriver is ISwitcherControl);
        Assert.False(vhDriver is ITallyDisplay);

        await using var swpTransport = new FakeTransport();
        await using var swpDriver = new Swp08Driver(new Device("swp-cfg", "SWP", "VideoRouter", "Swp08", "127.0.0.1:8910"), swpTransport, bus);
        IDeviceDriver swpAsBase = swpDriver;
        Assert.False(swpAsBase is IRouterConfigurationControl);

        await using var httpTransport = new HttpRestTransport(new HttpRestTransportOptions(new Uri("http://127.0.0.1:8080")));
        await using var nmosDriver = new NmosRouterDriver(new Device("nmos-cfg", "NMOS", "VideoRouter", "Nmos", "127.0.0.1:8080"), httpTransport, bus);
        IDeviceDriver nmosAsBase = nmosDriver;
        Assert.False(nmosAsBase is IRouterConfigurationControl);
    }

    [Fact]
    public async Task Driver_ParsesFullV28Prelude_AndExposesTelemetryAndOwnership()
    {
        using var bus = new InMemoryEventBus();
        await using var transport = new FakeTransport();
        await using var driver = new VideohubDriver(CreateDevice(), transport, bus);
        await driver.StartAsync();

        const string dump =
            "PROTOCOL PREAMBLE:\n" +
            "Version: 2.8\n\n" +
            "VIDEOHUB DEVICE:\n" +
            "Device present: true\n" +
            "Model name: Blackmagic Videohub 40x40 12G\n" +
            "Friendly name: Studio A Router\n" +
            "Video inputs: 3\n" +
            "Video outputs: 3\n" +
            "Video monitoring outputs: 1\n" +
            "Serial ports: 2\n\n" +
            "CONFIGURATION:\n" +
            "Take Mode: true\n\n" +
            "INPUT LABELS:\n" +
            "0 Cam 1\n" +
            "1 Cam 2\n" +
            "2 Cam 3\n\n" +
            "OUTPUT LABELS:\n" +
            "0 PGM\n" +
            "1 PVW\n" +
            "2 AUX 1\n\n" +
            "VIDEO OUTPUT ROUTING:\n" +
            "0 0\n" +
            "1 1\n" +
            "2 2\n\n" +
            "VIDEO OUTPUT LOCKS:\n" +
            "0 U\n" +
            "1 O\n" +
            "2 L\n\n" +
            "SERIAL PORT DIRECTIONS:\n" +
            "0 control\n" +
            "1 auto\n\n" +
            "VIDEO INPUT STATUS:\n" +
            "0 BNC\n" +
            "1 Optical\n" +
            "2 None\n\n" +
            "VIDEO OUTPUT STATUS:\n" +
            "0 BNC\n" +
            "1 None\n\n" +
            "END PRELUDE:\n\n";

        transport.EnqueueIncoming(Encoding.UTF8.GetBytes(dump));

        var deadline = DateTimeOffset.UtcNow.AddSeconds(3);
        while (DateTimeOffset.UtcNow < deadline && !(await driver.GetConfigurationAsync()).InitialDumpCompleted)
        {
            await Task.Delay(15);
        }

        var cfg = await driver.GetConfigurationAsync();
        Assert.True(cfg.InitialDumpCompleted);
        Assert.Equal("2.8", cfg.ProtocolVersion);
        Assert.Equal("Blackmagic Videohub 40x40 12G", cfg.ModelName);
        Assert.Equal("Studio A Router", cfg.FriendlyName);
        Assert.True(cfg.TakeMode);
        Assert.Equal(SerialPortDirection.Control, cfg.SerialPortDirections[0]);
        Assert.Equal(SerialPortDirection.Auto, cfg.SerialPortDirections[1]);
        Assert.Equal(PortHardwareStatus.Bnc, cfg.VideoInputStatuses[0]);
        Assert.Equal(PortHardwareStatus.Optical, cfg.VideoInputStatuses[1]);
        Assert.Equal(PortHardwareStatus.None, cfg.VideoInputStatuses[2]);
        Assert.Equal(PortHardwareStatus.Bnc, cfg.VideoOutputStatuses[0]);
        Assert.Equal(PortHardwareStatus.None, cfg.VideoOutputStatuses[1]);
        Assert.Equal(RouterLockOwnership.Unlocked, cfg.VideoOutputLocks[0]);
        Assert.Equal(RouterLockOwnership.Owned, cfg.VideoOutputLocks[1]);
        Assert.Equal(RouterLockOwnership.LockedByOther, cfg.VideoOutputLocks[2]);

        var crosspoints = await driver.GetCrosspointsAsync();
        Assert.Equal(RouterLockOwnership.Unlocked, crosspoints.Single(c => c.DestinationIndex == 0).LockOwnership);
        Assert.Equal(RouterLockOwnership.Owned, crosspoints.Single(c => c.DestinationIndex == 1).LockOwnership);
        Assert.Equal(RouterLockOwnership.LockedByOther, crosspoints.Single(c => c.DestinationIndex == 2).LockOwnership);

        var ports = await driver.GetPortsAsync();
        Assert.Equal(RouterLockOwnership.Owned, ports.Single(p => p.Direction == RouterPortDirection.Output && p.Level == "Video" && p.Index == 1).LockOwnership);
        Assert.Equal(RouterLockOwnership.LockedByOther, ports.Single(p => p.Direction == RouterPortDirection.Output && p.Level == "Video" && p.Index == 2).LockOwnership);

        var telemetry = await ((ITelemetryProvider)driver).PollParametersAsync();
        Assert.Contains(telemetry, p => p.Id == "model_name" && Equals(p.Value, "Blackmagic Videohub 40x40 12G"));
        Assert.Contains(telemetry, p => p.Id == "protocol_version" && Equals(p.Value, "2.8"));
        Assert.Contains(telemetry, p => p.Id == "take_mode" && Equals(p.Value, true));
        Assert.Contains(telemetry, p => p.Id == "locked_outputs" && Equals(p.Value, 2));
    }

    [Fact]
    public async Task Driver_ConfigurationCommands_UpdateStatePublishEvents_AndRejectBadLabels()
    {
        using var bus = new InMemoryEventBus();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await using var transport = new FakeTransport();
        var sentCommands = new List<string>();

        transport.OnSendAsync = (bytes, _) =>
        {
            var text = Encoding.UTF8.GetString(bytes);
            sentCommands.Add(text);
            if (text.StartsWith("INPUT LABELS:\n", StringComparison.Ordinal) ||
                text.StartsWith("OUTPUT LABELS:\n", StringComparison.Ordinal) ||
                text.StartsWith("MONITORING OUTPUT LABELS:\n", StringComparison.Ordinal) ||
                text.StartsWith("SERIAL PORT LABELS:\n", StringComparison.Ordinal) ||
                text.StartsWith("CONFIGURATION:\n", StringComparison.Ordinal) ||
                text.StartsWith("SERIAL PORT DIRECTIONS:\n", StringComparison.Ordinal) ||
                text.StartsWith("VIDEO OUTPUT LOCKS:\n", StringComparison.Ordinal))
            {
                transport.EnqueueIncoming(Encoding.UTF8.GetBytes("ACK\n\n"));
            }
            return Task.CompletedTask;
        };

        await using var driver = new VideohubDriver(CreateDevice(), transport, bus);
        await driver.StartAsync(cts.Token);

        transport.EnqueueIncoming(Encoding.UTF8.GetBytes(
            "PROTOCOL PREAMBLE:\nVersion: 2.8\n\n" +
            "VIDEOHUB DEVICE:\nVideo inputs: 2\nVideo outputs: 2\nVideo monitoring outputs: 1\nSerial ports: 1\n\n" +
            "VIDEO OUTPUT ROUTING:\n0 0\n1 1\n\n" +
            "VIDEO OUTPUT LOCKS:\n0 U\n1 L\n\n" +
            "END PRELUDE:\n\n"));

        var deadline = DateTimeOffset.UtcNow.AddSeconds(3);
        while (DateTimeOffset.UtcNow < deadline && !(await driver.GetConfigurationAsync(cts.Token)).InitialDumpCompleted)
        {
            await Task.Delay(15, cts.Token);
        }

        var inventoryEvents = new List<RouterInventoryChangedEvent>();
        var configEvents = new List<RouterConfigurationChangedEvent>();
        var paramEvents = new List<ParameterChangedEvent>();

        var readerTask = Task.Run(async () =>
        {
            await foreach (var evt in bus.SubscribeAllAsync(cts.Token))
            {
                switch (evt)
                {
                    case RouterInventoryChangedEvent inv:
                        inventoryEvents.Add(inv);
                        break;
                    case RouterConfigurationChangedEvent cfgEvt:
                        configEvents.Add(cfgEvt);
                        break;
                    case ParameterChangedEvent paramEvt:
                        paramEvents.Add(paramEvt);
                        break;
                }
            }
        }, cts.Token);

        // Give subscriber loop a moment to attach.
        await Task.Delay(50, cts.Token);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            driver.SetPortLabelAsync(RouterPortDirection.Input, 0, "Bad\nLabel", "Video", cts.Token));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            driver.SetPortLabelAsync(RouterPortDirection.Input, 0, "Bad\rLabel", "Video", cts.Token));

        await driver.SetPortLabelAsync(RouterPortDirection.Input, 0, "Camera A", "Video", cts.Token);
        await driver.SetPortLabelAsync(RouterPortDirection.Output, 0, "Program Main", "Video", cts.Token);
        await driver.SetPortLabelAsync(RouterPortDirection.Output, 0, "Multiview 1", "Monitoring", cts.Token);
        await driver.SetPortLabelAsync(RouterPortDirection.Output, 0, "Deck 1", "Serial", cts.Token);

        var ports = await driver.GetPortsAsync(cts.Token);
        Assert.Contains(ports, p => p.Direction == RouterPortDirection.Input && p.Level == "Video" && p.Index == 0 && p.Label == "Camera A");
        Assert.Contains(ports, p => p.Direction == RouterPortDirection.Output && p.Level == "Video" && p.Index == 0 && p.Label == "Program Main");
        Assert.Contains(ports, p => p.Direction == RouterPortDirection.Output && p.Level == "Monitoring" && p.Index == 0 && p.Label == "Multiview 1");
        Assert.Contains(ports, p => p.Direction == RouterPortDirection.Output && p.Level == "Serial" && p.Index == 0 && p.Label == "Deck 1");

        var afterGlobalTake = await driver.SetTakeModeAsync(true, null, cts.Token);
        Assert.True(afterGlobalTake.TakeMode);
        Assert.Contains(sentCommands, c => c == "CONFIGURATION:\nTake Mode: true\n\n");

        var afterOutTake = await driver.SetTakeModeAsync(false, outputIndex: 1, cts.Token);
        Assert.False(afterOutTake.OutputTakeModes[1]);
        Assert.Contains(sentCommands, c => c == "CONFIGURATION:\nTake Mode 1: false\n\n");

        var afterSerial = await driver.SetSerialPortDirectionAsync(0, SerialPortDirection.Control, cts.Token);
        Assert.Equal(SerialPortDirection.Control, afterSerial.SerialPortDirections[0]);
        Assert.Contains(sentCommands, c => c == "SERIAL PORT DIRECTIONS:\n0 control\n\n");

        var forceUnlocked = await driver.SetOutputLockAsync(1, isLocked: false, level: "Video", forceUnlock: true, cts.Token);
        Assert.False(forceUnlocked.IsLocked);
        Assert.Equal(RouterLockOwnership.Unlocked, forceUnlocked.LockOwnership);
        Assert.Contains(sentCommands, c => c == "VIDEO OUTPUT LOCKS:\n1 F\n\n");

        deadline = DateTimeOffset.UtcNow.AddSeconds(2);
        while (DateTimeOffset.UtcNow < deadline && (inventoryEvents.Count < 4 || configEvents.Count < 3 || !paramEvents.Any(p => p.Parameter.Id == "take_mode")))
        {
            await Task.Delay(20, cts.Token);
        }

        Assert.True(inventoryEvents.Count >= 4);
        Assert.True(configEvents.Count >= 3);
        Assert.Contains(paramEvents, p => p.Parameter.Id == "take_mode");

        await cts.CancelAsync();
        try { await readerTask; } catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task SimulatorV28_SynchronizesLabelsTakeModeSerialDirectionsAndLockOwnership_AcrossClients()
    {
        var options = new VideohubProfileOptions
        {
            ModelName = "Blackmagic Videohub 20x20 12G",
            VideoInputs = 4,
            VideoOutputs = 4,
            MonitoringOutputs = 2,
            SerialPorts = 2,
            LockedOutputs = [3],
            TakeMode = false
        };

        await using var simulator = new VideohubTcpSimulator(options, port: 0);
        await simulator.StartListeningAsync();

        var transportOpts = new TcpTransportOptions("127.0.0.1", simulator.Port)
        {
            ConnectTimeout = TimeSpan.FromSeconds(1),
            ReadTimeout = TimeSpan.FromMilliseconds(200),
            WriteTimeout = TimeSpan.FromSeconds(1)
        };

        using var bus1 = new InMemoryEventBus();
        using var bus2 = new InMemoryEventBus();
        await using var t1 = new TcpTransport(transportOpts);
        await using var t2 = new TcpTransport(transportOpts);
        await using var d1 = new VideohubDriver(CreateDevice("vh-c1", $"127.0.0.1:{simulator.Port}"), t1, bus1);
        await using var d2 = new VideohubDriver(CreateDevice("vh-c2", $"127.0.0.1:{simulator.Port}"), t2, bus2);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await d1.StartAsync(cts.Token);
        await d2.StartAsync(cts.Token);

        await WaitUntilAsync(async () =>
            (await d1.GetConfigurationAsync(cts.Token)).InitialDumpCompleted &&
            (await d2.GetConfigurationAsync(cts.Token)).InitialDumpCompleted);

        var c1Init = await d1.GetConfigurationAsync(cts.Token);
        var c2Init = await d2.GetConfigurationAsync(cts.Token);
        Assert.Equal("2.8", c1Init.ProtocolVersion);
        Assert.Equal("2.8", c2Init.ProtocolVersion);
        Assert.Equal(RouterLockOwnership.LockedByOther, c1Init.VideoOutputLocks[3]);
        Assert.Equal(RouterLockOwnership.LockedByOther, c2Init.VideoOutputLocks[3]);
        Assert.Equal(SerialPortDirection.Auto, c1Init.SerialPortDirections[0]);
        Assert.Equal(PortHardwareStatus.Bnc, c1Init.VideoOutputStatuses[0]);

        // Client 1 renames Input 0 -> Client 2 sees updated label.
        await d1.SetPortLabelAsync(RouterPortDirection.Input, 0, "Main Studio Cam", "Video", cts.Token);
        await WaitUntilAsync(async () =>
            (await d2.GetPortsAsync(cts.Token)).Any(p => p.Direction == RouterPortDirection.Input && p.Index == 0 && p.Label == "Main Studio Cam"));

        // Client 1 enables Take Mode and switches Serial 0 to Control -> Client 2 receives both.
        await d1.SetTakeModeAsync(true, null, cts.Token);
        await d1.SetSerialPortDirectionAsync(0, SerialPortDirection.Control, cts.Token);
        await WaitUntilAsync(async () =>
        {
            var cfg = await d2.GetConfigurationAsync(cts.Token);
            return cfg.TakeMode && cfg.SerialPortDirections.TryGetValue(0, out var dir) && dir == SerialPortDirection.Control;
        });

        // Client 1 locks Output 1 -> Client 1 sees Owned, Client 2 sees LockedByOther.
        await d1.SetOutputLockAsync(1, isLocked: true, level: "Video", forceUnlock: false, cts.Token);
        await WaitUntilAsync(async () =>
            (await d1.GetConfigurationAsync(cts.Token)).VideoOutputLocks[1] == RouterLockOwnership.Owned &&
            (await d2.GetConfigurationAsync(cts.Token)).VideoOutputLocks[1] == RouterLockOwnership.LockedByOther);

        // Client 2 attempting normal unlock on someone else's lock fails (NAK).
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            d2.SetOutputLockAsync(1, isLocked: false, level: "Video", forceUnlock: false, cts.Token));

        // Client 2 ForceUnlock succeeds and clears both clients.
        await d2.SetOutputLockAsync(1, isLocked: false, level: "Video", forceUnlock: true, cts.Token);
        await WaitUntilAsync(async () =>
            (await d1.GetConfigurationAsync(cts.Token)).VideoOutputLocks[1] == RouterLockOwnership.Unlocked &&
            (await d2.GetConfigurationAsync(cts.Token)).VideoOutputLocks[1] == RouterLockOwnership.Unlocked);
    }

    [Fact]
    public async Task Api_RouterConfigEndpoints_BroadcastSignalR_EnforceRbac_AndAudit()
    {
        await using var factory = new AuthEnabledApiFactory();
        await factory.InitializeAsync();
        using var client = factory.CreateClient();

        var registry = factory.Services.GetRequiredService<IDeviceRegistry>();
        var eventBus = factory.Services.GetRequiredService<IEventBus>();

        await using var vhTransport = new FakeTransport();
        vhTransport.OnSendAsync = (bytes, _) =>
        {
            var text = Encoding.UTF8.GetString(bytes);
            if (text.StartsWith("INPUT LABELS:\n", StringComparison.Ordinal) ||
                text.StartsWith("CONFIGURATION:\n", StringComparison.Ordinal) ||
                text.StartsWith("SERIAL PORT DIRECTIONS:\n", StringComparison.Ordinal))
            {
                vhTransport.EnqueueIncoming(Encoding.UTF8.GetBytes("ACK\n\n"));
            }
            return Task.CompletedTask;
        };

        var vhDevice = new Device("vh-api-cfg", "API Config VH", "VideoRouter", "Videohub", "127.0.0.1:9990");
        await using var vhDriver = new VideohubDriver(vhDevice, vhTransport, eventBus);
        await vhDriver.StartAsync();
        registry.Register(vhDriver);

        vhTransport.EnqueueIncoming(Encoding.UTF8.GetBytes(
            "PROTOCOL PREAMBLE:\nVersion: 2.8\n\n" +
            "VIDEOHUB DEVICE:\nModel name: Smart Videohub 12x12\nVideo inputs: 2\nVideo outputs: 2\nSerial ports: 1\n\n" +
            "CONFIGURATION:\nTake Mode: false\n\n" +
            "SERIAL PORT DIRECTIONS:\n0 auto\n\n" +
            "END PRELUDE:\n\n"));

        await WaitUntilAsync(async () => (await vhDriver.GetConfigurationAsync()).InitialDumpCompleted);

        var viewerToken = await LoginAsync(client, "viewer", "viewer-pass");
        var opToken = await LoginAsync(client, "op", "op-pass");
        var adminToken = await LoginAsync(client, "admin", "admin-pass");

        var configEventTcs = new TaskCompletionSource<RouterConfigurationChangedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var hub = new HubConnectionBuilder()
            .WithUrl(
                new Uri(factory.Server.BaseAddress, "/hubs/monitoring"),
                options =>
                {
                    options.Transports = HttpTransportType.LongPolling;
                    options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                    options.AccessTokenProvider = () => Task.FromResult<string?>(viewerToken);
                })
            .AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()))
            .Build();

        hub.On<RouterConfigurationChangedEvent>("RouterConfigurationChanged", evt =>
        {
            if (evt.DeviceId == "vh-api-cfg" && evt.Configuration.TakeMode)
            {
                configEventTcs.TrySetResult(evt);
            }
        });
        await hub.StartAsync();

        // Viewer can read config.
        SetBearer(client, viewerToken);
        var cfg = await client.GetFromJsonAsync<RouterConfigurationSnapshot>("/api/devices/vh-api-cfg/router-config", JsonOptions);
        Assert.NotNull(cfg);
        Assert.Equal("2.8", cfg!.ProtocolVersion);
        Assert.False(cfg.TakeMode);

        // Non-config device -> 400; missing device -> 404.
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/devices/missing-vh/router-config")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/devices/sim-server-1/router-config")).StatusCode);

        // Viewer cannot rename label -> 403.
        var viewerLabel = await client.PutAsJsonAsync(
            "/api/devices/vh-api-cfg/ports/label",
            new SetPortLabelRequest(RouterPortDirection.Input, 0, "Denied"),
            JsonOptions);
        Assert.Equal(HttpStatusCode.Forbidden, viewerLabel.StatusCode);

        // Operator can rename label -> 200.
        SetBearer(client, opToken);
        var opLabel = await client.PutAsJsonAsync(
            "/api/devices/vh-api-cfg/ports/label",
            new SetPortLabelRequest(RouterPortDirection.Input, 0, "Studio Cam 1"),
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, opLabel.StatusCode);

        // Operator cannot change Take Mode or Serial Direction -> 403.
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync(
            "/api/devices/vh-api-cfg/router-config/take-mode",
            new SetTakeModeRequest(true),
            JsonOptions)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync(
            "/api/devices/vh-api-cfg/router-config/serial-direction",
            new SetSerialDirectionRequest(0, SerialPortDirection.Control),
            JsonOptions)).StatusCode);

        // Admin changes Take Mode & Serial Direction -> 200 + SignalR event.
        SetBearer(client, adminToken);
        var takeResp = await client.PutAsJsonAsync(
            "/api/devices/vh-api-cfg/router-config/take-mode",
            new SetTakeModeRequest(true),
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, takeResp.StatusCode);
        var updatedTake = await takeResp.Content.ReadFromJsonAsync<RouterConfigurationSnapshot>(JsonOptions);
        Assert.True(updatedTake!.TakeMode);

        var serialResp = await client.PutAsJsonAsync(
            "/api/devices/vh-api-cfg/router-config/serial-direction",
            new SetSerialDirectionRequest(0, SerialPortDirection.Control),
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, serialResp.StatusCode);
        var updatedSerial = await serialResp.Content.ReadFromJsonAsync<RouterConfigurationSnapshot>(JsonOptions);
        Assert.Equal(SerialPortDirection.Control, updatedSerial!.SerialPortDirections[0]);

        var signalREvt = await configEventTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(signalREvt.Configuration.TakeMode);

        // Verify audit logs recorded.
        var audits = await client.GetFromJsonAsync<List<AuditLogEntry>>("/api/audit?limit=50", JsonOptions);
        Assert.NotNull(audits);
        Assert.Contains(audits!, a => a.Action == "ROUTER_LABEL_SET" && a.TargetId == "vh-api-cfg" && a.Actor == "op");
        Assert.Contains(audits!, a => a.Action == "ROUTER_CONFIG_SET" && a.TargetId == "vh-api-cfg" && a.Actor == "admin");
    }

    private static async Task<string> LoginAsync(HttpClient client, string username, string password)
    {
        var resp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(username, password), JsonOptions);
        resp.EnsureSuccessStatusCode();
        var body = await resp.Content.ReadFromJsonAsync<LoginResponse>(JsonOptions);
        return body!.Token;
    }

    private static void SetBearer(HttpClient client, string token) =>
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

    private static async Task WaitUntilAsync(Func<Task<bool>> predicate, int timeoutMs = 4000)
    {
        var deadline = DateTimeOffset.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (await predicate())
            {
                return;
            }
            await Task.Delay(20);
        }

        Assert.Fail("Condition was not met before timeout.");
    }
}
