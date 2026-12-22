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
using Broadcast.Drivers.HyperDeck;
using Broadcast.Infrastructure.Messaging;
using Broadcast.Infrastructure.Profiles;
using Broadcast.Infrastructure.Runtime;
using Broadcast.Infrastructure.Scheduling;
using Broadcast.Protocols.HyperDeck;
using Broadcast.Simulators;
using Broadcast.Simulators.Profiles;
using Broadcast.Tests.Fakes;
using Broadcast.Transports;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

namespace Broadcast.Tests;

public sealed class HyperDeckTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public void HyperDeckCodec_DecodesAllCoreResponses_IncludingByteByByteFragmentation()
    {
        var codec = new HyperDeckCodec();
        var stream =
            "500 connection info:\r\nprotocol version: 1.12\r\nmodel: HyperDeck Studio HD Pro\r\n\r\n" +
            "200 ok\r\n" +
            "208 transport info:\r\nstatus: stopped\r\nspeed: 0\r\nslot id: 1\r\nclip id: 2\r\nsingle clip: false\r\ndisplay timecode: 01:02:03:04\r\ntimecode: 01:02:03:04\r\nvideo format: 1080p50\r\nloop: false\r\n\r\n" +
            "508 transport info:\r\nstatus: record\r\nspeed: 100\r\nslot id: 1\r\nclip id: 3\r\ndisplay timecode: 01:02:05:10\r\n\r\n" +
            "202 slot info:\r\nslot id: 1\r\nstatus: mounted\r\nvolume name: SSD_A\r\nrecording time: 7200\r\nvideo format: 1080p50\r\n\r\n" +
            "502 slot info:\r\nslot id: 2\r\nstatus: empty\r\nvolume name: none\r\nrecording time: 0\r\n\r\n" +
            "205 clips info:\r\nclip count: 2\r\n1: ShowOpen_001.mov 00:00:00:00 00:02:15:00\r\n2: Studio Promo Final.mov 00:02:15:00 00:01:30:12\r\n\r\n" +
            "105 no disk\r\n" +
            "100 syntax error\r\n";

        var allBytes = Encoding.UTF8.GetBytes(stream);
        var pending = new List<byte>();
        var decoded = new List<HyperDeckMessage>();

        foreach (var b in allBytes)
        {
            pending.Add(b);
            var mem = new ReadOnlyMemory<byte>(pending.ToArray());
            while (codec.TryDecode(ref mem, out var msg))
            {
                Assert.NotNull(msg);
                decoded.Add(msg!);
            }

            pending = mem.ToArray().ToList();
        }

        Assert.Empty(pending);
        Assert.Equal(9, decoded.Count);

        Assert.Equal(HyperDeckMessageKind.ConnectionInfo, decoded[0].Kind);
        Assert.True(decoded[0].TryToConnectionInfo(out var model, out var version));
        Assert.Equal("HyperDeck Studio HD Pro", model);
        Assert.Equal("1.12", version);

        Assert.Equal(HyperDeckMessageKind.Ok, decoded[1].Kind);
        Assert.Equal(200, decoded[1].StatusCode);

        Assert.Equal(HyperDeckMessageKind.TransportInfo, decoded[2].Kind);
        Assert.False(decoded[2].IsAsyncNotification);
        Assert.True(decoded[2].TryToTransportUpdate(out var tr));
        Assert.Equal(MediaTransportStatus.Stopped, tr!.Status);
        Assert.Equal(1, tr.SlotId);
        Assert.Equal(2, tr.ClipId);
        Assert.Equal("01:02:03:04", tr.Timecode);
        Assert.Equal("1080p50", tr.VideoFormat);

        Assert.Equal(HyperDeckMessageKind.AsyncTransportInfo, decoded[3].Kind);
        Assert.True(decoded[3].IsAsyncNotification);
        Assert.True(decoded[3].TryToTransportUpdate(out var atr));
        Assert.Equal(MediaTransportStatus.Recording, atr!.Status);
        Assert.Equal(100, atr.Speed);

        Assert.Equal(HyperDeckMessageKind.SlotInfo, decoded[4].Kind);
        Assert.True(decoded[4].TryToSlotInfo(out var slot1));
        Assert.Equal(1, slot1!.SlotId);
        Assert.Equal("mounted", slot1.Status);
        Assert.Equal("SSD_A", slot1.VolumeName);
        Assert.Equal(7200, slot1.RecordingTimeSeconds);

        Assert.Equal(HyperDeckMessageKind.AsyncSlotInfo, decoded[5].Kind);
        Assert.True(decoded[5].IsAsyncNotification);
        Assert.True(decoded[5].TryToSlotInfo(out var slot2));
        Assert.Equal(2, slot2!.SlotId);
        Assert.Equal("empty", slot2.Status);

        Assert.Equal(HyperDeckMessageKind.ClipsInfo, decoded[6].Kind);
        Assert.True(decoded[6].TryToClips(out var clips));
        Assert.Equal(2, clips.Count);
        Assert.Equal("ShowOpen_001.mov", clips[0].Name);
        Assert.Equal("Studio Promo Final.mov", clips[1].Name);
        Assert.Equal("00:02:15:00", clips[1].StartTimecode);
        Assert.Equal("00:01:30:12", clips[1].Duration);

        Assert.True(decoded[7].IsError);
        Assert.Equal(105, decoded[7].StatusCode);
        Assert.Equal("no disk", decoded[7].StatusText);

        Assert.True(decoded[8].IsError);
        Assert.Equal(100, decoded[8].StatusCode);
    }

    [Fact]
    public void HyperDeckCodec_EncodesCommandsCorrectly()
    {
        var codec = new HyperDeckCodec();
        Assert.Equal("transport info\r\n", Encoding.UTF8.GetString(codec.EncodeCommand(HyperDeckCommand.TransportInfo).Span));
        Assert.Equal("slot info: slot id: 1\r\n", Encoding.UTF8.GetString(codec.EncodeCommand(HyperDeckCommand.SlotInfo(1)).Span));
        Assert.Equal("clips get\r\n", Encoding.UTF8.GetString(codec.EncodeCommand(HyperDeckCommand.ClipsGet).Span));
        Assert.Equal("notify: transport: true\r\n", Encoding.UTF8.GetString(codec.EncodeCommand(HyperDeckCommand.Notify(transport: true)).Span));
        Assert.Equal("notify: slot: true\r\n", Encoding.UTF8.GetString(codec.EncodeCommand(HyperDeckCommand.Notify(slot: true)).Span));
        Assert.Equal("play\r\n", Encoding.UTF8.GetString(codec.EncodeCommand(HyperDeckCommand.Play(100)).Span));
        Assert.Equal("play: speed: 200\r\n", Encoding.UTF8.GetString(codec.EncodeCommand(HyperDeckCommand.Play(200)).Span));
        Assert.Equal("stop\r\n", Encoding.UTF8.GetString(codec.EncodeCommand(HyperDeckCommand.Stop).Span));
        Assert.Equal("record\r\n", Encoding.UTF8.GetString(codec.EncodeCommand(HyperDeckCommand.Record()).Span));
        Assert.Equal("record: name: News_Take1\r\n", Encoding.UTF8.GetString(codec.EncodeCommand(HyperDeckCommand.Record("News_Take1")).Span));
        Assert.Equal("slot select: slot id: 2\r\n", Encoding.UTF8.GetString(codec.EncodeCommand(HyperDeckCommand.SlotSelect(2)).Span));
        Assert.Equal("goto: clip id: 3\r\n", Encoding.UTF8.GetString(codec.EncodeCommand(HyperDeckCommand.GotoClip(3)).Span));
    }

    [Fact]
    public async Task HyperDeckDriver_RespectsIsp_HandlesAsyncNotifications_AndPropagatesErrors()
    {
        using var eventBus = new InMemoryEventBus();
        var receivedEvents = new List<IDomainEvent>();
        using var subCts = new CancellationTokenSource();
        var collector = Task.Run(async () =>
        {
            await foreach (var ev in eventBus.SubscribeAllAsync(subCts.Token))
            {
                lock (receivedEvents)
                {
                    receivedEvents.Add(ev);
                }
            }
        });

        await using var transport = new FakeTransport();
        var nextError = false;
        transport.OnSendAsync = (bytes, _) =>
        {
            var cmd = Encoding.UTF8.GetString(bytes).Trim();
            if (nextError && cmd.StartsWith("slot select:", StringComparison.OrdinalIgnoreCase))
            {
                nextError = false;
                transport.EnqueueIncoming(Encoding.UTF8.GetBytes("105 no disk\r\n"));
                return Task.CompletedTask;
            }

            var reply = cmd switch
            {
                var s when s.StartsWith("notify:", StringComparison.OrdinalIgnoreCase) => "200 ok\r\n",
                "transport info" => "208 transport info:\r\nstatus: stopped\r\nspeed: 0\r\nslot id: 1\r\nclip id: 1\r\ndisplay timecode: 01:00:00:00\r\nvideo format: 1080p50\r\n\r\n",
                "slot info: slot id: 1" => "202 slot info:\r\nslot id: 1\r\nstatus: mounted\r\nvolume name: SSD_A\r\nrecording time: 7200\r\nvideo format: 1080p50\r\n\r\n",
                "slot info: slot id: 2" => "202 slot info:\r\nslot id: 2\r\nstatus: empty\r\nvolume name: none\r\nrecording time: 0\r\n\r\n",
                "clips get" => "205 clips info:\r\nclip count: 1\r\n1: TestClip.mov 00:00:00:00 00:01:00:00\r\n\r\n",
                _ => "200 ok\r\n"
            };
            transport.EnqueueIncoming(Encoding.UTF8.GetBytes(reply));
            return Task.CompletedTask;
        };

        var device = new Device("hd-fake", "HyperDeck Fake", "MediaRecorder", "HyperDeck", "127.0.0.1:9993");
        await using var driver = new HyperDeckDriver(device, transport, eventBus);

        // ISP capability checks (upcast to avoid CS0184).
        IDeviceDriver asDriver = driver;
        Assert.True(asDriver is IMediaRecorderControl);
        Assert.True(asDriver is ITelemetryProvider);
        Assert.False(asDriver is IRouterControl);
        Assert.False(asDriver is IAlarmSource);
        Assert.False(asDriver is ITallyDisplay);
        Assert.False(asDriver is ISwitcherControl);

        // Enqueue 500 banner before StartAsync handshake.
        transport.EnqueueIncoming(Encoding.UTF8.GetBytes("500 connection info:\r\nprotocol version: 1.12\r\nmodel: HyperDeck Studio HD Pro\r\n\r\n"));
        await driver.StartAsync();

        var state = await driver.GetRecorderStateAsync();
        Assert.Equal("HyperDeck Studio HD Pro", state.ModelName);
        Assert.Equal(MediaTransportStatus.Stopped, state.Status);
        Assert.Equal(2, state.Slots.Count);
        Assert.Single(state.Clips);

        // Async 508 updates state out-of-band without breaking subsequent commands.
        transport.EnqueueIncoming(Encoding.UTF8.GetBytes("508 transport info:\r\nstatus: play\r\nspeed: 100\r\nslot id: 1\r\nclip id: 1\r\ndisplay timecode: 01:00:05:00\r\n\r\n"));
        await WaitUntilAsync(async () => (await driver.GetRecorderStateAsync()).Status == MediaTransportStatus.Playing, TimeSpan.FromSeconds(2));

        var parameters = await driver.PollParametersAsync();
        Assert.Contains(parameters, p => p.Id == "recorder.status" && Equals(p.Value, "Playing"));
        Assert.Contains(parameters, p => p.Id == "recorder.slot1.remaining_sec" && Equals(p.Value, 7200));

        // Error 105 surfaces as InvalidOperationException.
        nextError = true;
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => driver.SelectSlotAsync(2));
        Assert.Contains("105", ex.Message);

        await subCts.CancelAsync();
        try { await collector; } catch (OperationCanceledException) { }

        lock (receivedEvents)
        {
            Assert.Contains(receivedEvents, e => e is MediaRecorderStateChangedEvent);
            Assert.Contains(receivedEvents, e => e is ParameterChangedEvent);
        }
    }

    [Fact]
    public async Task HyperDeckDriver_IntegratesWithTcpSimulator_AndHandlesReconnectAlarm()
    {
        await using var sim = new HyperDeckTcpSimulator(port: 0, bindAddress: IPAddress.Loopback);
        await sim.StartListeningAsync();

        using var eventBus = new InMemoryEventBus();
        var alarms = new List<IDomainEvent>();
        using var subCts = new CancellationTokenSource();
        var collector = Task.Run(async () =>
        {
            await foreach (var ev in eventBus.SubscribeAllAsync(subCts.Token))
            {
                if (ev is AlarmRaisedEvent or AlarmClearedEvent)
                {
                    lock (alarms)
                    {
                        alarms.Add(ev);
                    }
                }
            }
        });

        var device = new Device("hd-sim", "HyperDeck Sim", "MediaRecorder", "HyperDeck", $"127.0.0.1:{sim.Port}");
        await using var transport = new TcpTransport(new TcpTransportOptions("127.0.0.1", sim.Port));
        await using var driver = new HyperDeckDriver(device, transport, eventBus, reconnectDelay: TimeSpan.FromMilliseconds(150));

        await driver.StartAsync();
        IMediaRecorderControl recorder = driver;

        var initial = await recorder.GetRecorderStateAsync();
        Assert.Equal(MediaTransportStatus.Stopped, initial.Status);
        Assert.Equal(2, initial.Slots.Count);
        Assert.Equal(3, initial.Clips.Count);

        await recorder.RecordAsync("Take_01.mov");
        Assert.Equal(MediaTransportStatus.Recording, (await recorder.GetRecorderStateAsync()).Status);

        await recorder.StopAsync();
        var afterStop = await recorder.GetRecorderStateAsync();
        Assert.Equal(MediaTransportStatus.Stopped, afterStop.Status);
        Assert.Equal(4, afterStop.Clips.Count);
        Assert.Contains(afterStop.Clips, c => c.Name == "Take_01.mov");

        await recorder.SelectSlotAsync(2);
        Assert.Equal(2, (await recorder.GetRecorderStateAsync()).ActiveSlotId);

        await recorder.SelectClipAsync(1);
        Assert.Equal(1, (await recorder.GetRecorderStateAsync()).ActiveClipId);

        await recorder.PlayAsync(100);
        Assert.Equal(MediaTransportStatus.Playing, (await recorder.GetRecorderStateAsync()).Status);

        // Simulate connection drop and recovery.
        await sim.StopListeningAndDropClientsAsync();
        await WaitUntilAsync(() =>
        {
            lock (alarms)
            {
                return Task.FromResult(alarms.OfType<AlarmRaisedEvent>().Any(a => a.Alarm.Code == HyperDeckDriver.ConnectionLostAlarmCode));
            }
        }, TimeSpan.FromSeconds(5));

        await sim.StartListeningAsync();
        await WaitUntilAsync(() =>
        {
            lock (alarms)
            {
                return Task.FromResult(alarms.OfType<AlarmClearedEvent>().Any(a => a.Alarm.Code == HyperDeckDriver.ConnectionLostAlarmCode));
            }
        }, TimeSpan.FromSeconds(8));

        await subCts.CancelAsync();
        try { await collector; } catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task DriverFactory_And_SimulatorPresetCatalog_SupportHyperDeck()
    {
        using var eventBus = new InMemoryEventBus();
        await using var scheduler = new PollingScheduler();
        var loader = new SnmpProfileLoader();
        var factory = new DriverFactory(eventBus, scheduler, loader, new DriverFactoryOptions(Path.GetTempPath()));

        Assert.Contains("HyperDeck", factory.SupportedDriverTypes);
        var created = factory.Create(new DeviceConfiguration("hd-1", "HD 1", "HyperDeck", "127.0.0.1", 0));
        Assert.True(created is IMediaRecorderControl);
        Assert.True(created is ITelemetryProvider);

        var preset = SimulatorPresetCatalog.Get("hyperdeck-hd-pro");
        Assert.Equal(SimulatorProtocol.HyperDeck, preset.Protocol);
        Assert.Equal(HyperDeckConstants.DefaultPort, preset.Port);
    }

    [Fact]
    public async Task HyperDeckApi_EnforcesRbac_AuditsCommands_AndBroadcastsSignalR()
    {
        await using var sim = new HyperDeckTcpSimulator(port: 0, bindAddress: IPAddress.Loopback);
        await sim.StartListeningAsync();

        await using var factory = new AuthEnabledApiFactory();
        await factory.InitializeAsync();
        using var client = factory.CreateClient();

        var registry = factory.Services.GetRequiredService<IDeviceRegistry>();
        var eventBus = factory.Services.GetRequiredService<IEventBus>();
        var device = new Device("hd-api", "HyperDeck API", "MediaRecorder", "HyperDeck", $"127.0.0.1:{sim.Port}");
        await using var transport = new TcpTransport(new TcpTransportOptions("127.0.0.1", sim.Port));
        await using var driver = new HyperDeckDriver(device, transport, eventBus);
        await driver.StartAsync();
        registry.Register(driver);

        var viewerToken = await LoginAsync(client, "viewer", "viewer-pass");
        var operatorToken = await LoginAsync(client, "op", "op-pass");
        var adminToken = await LoginAsync(client, "admin", "admin-pass");

        var hubEvent = new TaskCompletionSource<MediaRecorderStateChangedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var hub = new HubConnectionBuilder()
            .WithUrl($"{client.BaseAddress}hubs/monitoring", opts =>
            {
                opts.Transports = HttpTransportType.LongPolling;
                opts.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                opts.AccessTokenProvider = () => Task.FromResult<string?>(viewerToken);
            })
            .AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()))
            .Build();
        hub.On<MediaRecorderStateChangedEvent>("MediaRecorderStateChanged", ev =>
        {
            if (ev.DeviceId == "hd-api" && ev.State.Status == MediaTransportStatus.Playing)
            {
                hubEvent.TrySetResult(ev);
            }
        });
        await hub.StartAsync();

        // Error checks.
        SetBearer(client, viewerToken);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/devices/missing/recorder")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/devices/sim-server-1/recorder")).StatusCode);

        // Viewer reads state, blocked from mutating.
        var stateResp = await client.GetAsync("/api/devices/hd-api/recorder");
        Assert.Equal(HttpStatusCode.OK, stateResp.StatusCode);
        var state = await stateResp.Content.ReadFromJsonAsync<MediaRecorderState>(JsonOptions);
        Assert.NotNull(state);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/devices/hd-api/recorder/play", new RecorderPlayRequest(100), JsonOptions)).StatusCode);

        // Operator controls transport & SignalR broadcasts.
        SetBearer(client, operatorToken);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/devices/hd-api/recorder/play", new RecorderPlayRequest(100), JsonOptions)).StatusCode);
        var received = await hubEvent.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(MediaTransportStatus.Playing, received.State.Status);

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/devices/hd-api/recorder/record", new RecorderRecordRequest("ApiTake"), JsonOptions)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/devices/hd-api/recorder/stop", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/devices/hd-api/recorder/slot", new RecorderSlotRequest(2), JsonOptions)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/devices/hd-api/recorder/clip", new RecorderClipRequest(1), JsonOptions)).StatusCode);

        // Admin checks audit log entries.
        SetBearer(client, adminToken);
        var audits = await client.GetFromJsonAsync<List<AuditLogEntry>>("/api/audit?limit=50", JsonOptions);
        Assert.Contains(audits!, a => a.Action == "RECORDER_CMD" && a.TargetId == "hd-api" && a.Succeeded);
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> predicate, TimeSpan timeout)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (await predicate())
            {
                return;
            }

            await Task.Delay(25);
        }

        Assert.True(await predicate(), $"Condition was not satisfied within {timeout}.");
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
}
