using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Broadcast.Api.Models;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Core;
using Broadcast.Drivers.Prtp;
using Broadcast.Infrastructure.Messaging;
using Broadcast.Protocols.Prtp;

namespace Broadcast.Tests;

public sealed class PrtpProtocolAndDriverTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public void K711AudioCodec_RoundTripsSamplesAndComputesDbfs()
    {
        // Zero / near-zero sample encodes to 0x80 (+1/-1 * 8) or 0x7F/0x80
        var silenceCode = K711AudioCodec.EncodeFromPcm16(0);
        var silenceDecoded = K711AudioCodec.DecodeToPcm16(silenceCode);
        Assert.InRange(silenceDecoded, (short)-24, (short)24);

        // Positive and negative full-range samples
        var posCode = K711AudioCodec.EncodeFromPcm16(12000);
        var posDecoded = K711AudioCodec.DecodeToPcm16(posCode);
        Assert.InRange(posDecoded, (short)11000, (short)13000);

        var negCode = K711AudioCodec.EncodeFromPcm16(-12000);
        var negDecoded = K711AudioCodec.DecodeToPcm16(negCode);
        Assert.InRange(negDecoded, (short)-13000, (short)-11000);

        // RMS dBFS
        Span<short> pcm = stackalloc short[K711AudioCodec.FrameSamples];
        pcm.Fill(0);
        Assert.Equal(-96.0, K711AudioCodec.ComputeRmsDbfs(pcm), precision: 1);

        pcm.Fill(16384);
        var loudDbfs = K711AudioCodec.ComputeRmsDbfs(pcm);
        Assert.InRange(loudDbfs, -7.0, -5.0);
    }

    [Fact]
    public void PrtpCodec_Crc8StuffingAndPacketFraming_RoundTripsDeterministically()
    {
        // Byte-stuffing must escape 0xFE and 0xFF inside payload
        byte[] payloadWithSpecials = [(byte)PrtpMessageType.Info, 0x05, 0xFE, 0xFF, 0x41];
        var framed = PrtpCodec.BuildControlFrame(payloadWithSpecials);
        Assert.Equal(PrtpCodec.EndOfFrameByte, framed[^1]);

        var codec = new PrtpCodec();
        var frames = codec.FeedControlBytes(framed);
        Assert.Single(frames);
        Assert.Equal(PrtpMessageType.Info, frames[0].MessageType);
        Assert.Equal(payloadWithSpecials, frames[0].Payload.ToArray());

        // Key event frame (pressed / released)
        var pressFrame = PrtpCodec.BuildKeyEventFrame(keyIndex: 3, pressed: true);
        var pressDecoded = codec.FeedControlBytes(pressFrame);
        Assert.Single(pressDecoded);
        Assert.Equal(PrtpMessageType.Info, pressDecoded[0].MessageType);
        Assert.Equal((byte)0x83, pressDecoded[0].Payload.Span[2]);

        // 268-byte UDP packet round-trip
        var audio = new byte[PrtpCodec.AudioPayloadSize];
        for (var i = 0; i < audio.Length; i++)
        {
            audio[i] = (byte)(i & 0xFF);
        }

        var packet = PrtpCodec.BuildAudioPacket(sequence: 42, audio, pressFrame.AsSpan(0, 3));
        Assert.Equal(PrtpCodec.AudioFrameSize, packet.Length);

        ReadOnlyMemory<byte> mem = packet;
        Assert.True(codec.TryDecode(ref mem, out var decoded));
        Assert.NotNull(decoded);
        Assert.Equal(0, mem.Length);
        Assert.Equal((byte)42, decoded!.Sequence);
        Assert.Equal(3, decoded.ControlBytes.Length);
        Assert.Equal(audio, decoded.AudioPayload.ToArray());
    }

    [Fact]
    public async Task PrtpIntercomDriver_UpdatesLedsLabelsHandlesKeysAndStreamsAudio()
    {
        using var eventBus = new InMemoryEventBus();
        var transport = new FakePrtpTransport();
        var device = new Device(
            Id: "intercom-1",
            Name: "Kroma TP5024",
            DeviceType: "IntercomPanel",
            Protocol: "Prtp",
            Endpoint: "127.0.0.1:8087",
            ConnectionState: ConnectionState.Disconnected);

        await using var driver = new PrtpIntercomDriver(
            device,
            transport,
            eventBus,
            defaultKeyCount: 8,
            txInterval: TimeSpan.FromMilliseconds(15));

        // ISP checks: driver implements IIntercomPanelControl and ITelemetryProvider
        Assert.IsAssignableFrom<IIntercomPanelControl>(driver);
        Assert.IsAssignableFrom<ITelemetryProvider>(driver);
        Assert.IsNotAssignableFrom<IRouterControl>(driver);

        var receivedEvents = new ConcurrentBag<IntercomStateChangedEvent>();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var eventSub = Task.Run(async () =>
        {
            await foreach (var ev in eventBus.SubscribeAsync<IntercomStateChangedEvent>(cts.Token))
            {
                receivedEvents.Add(ev);
            }
        }, cts.Token);

        await driver.StartAsync(cts.Token);

        // Build an Info frame: Identity (0xD0) = "TP5024"
        var modelPayload = new byte[3 + 6];
        modelPayload[0] = (byte)PrtpMessageType.Info;
        modelPayload[1] = 0x00;
        modelPayload[2] = (byte)PrtpInfoSubtype.Identity;
        Encoding.ASCII.GetBytes("TP5024").CopyTo(modelPayload, 3);
        var modelFrame = PrtpCodec.BuildControlFrame(modelPayload);

        // Build an Info frame: Key 0 Label (0x90 | (textLen + 1)), payload[3] = keyIndex (0), payload[4..] = "PROD-1"
        var labelPayload = new byte[4 + 6];
        labelPayload[0] = (byte)PrtpMessageType.Info;
        labelPayload[1] = 0x00;
        labelPayload[2] = (byte)((byte)PrtpInfoSubtype.LabelUpdate | 7);
        labelPayload[3] = 0x00;
        Encoding.ASCII.GetBytes("PROD-1").CopyTo(labelPayload, 4);
        var labelFrame = PrtpCodec.BuildControlFrame(labelPayload);

        // Build an Info frame: Key 0 LED Green Fixed (0x50 | 1 group = 0x51), bitmask = 0x01
        var ledFrame = PrtpCodec.BuildControlFrame([(byte)PrtpMessageType.Info, 0x00, (byte)PrtpInfoSubtype.LedGreenFixed | 0x01, 0x01]);

        var combinedCtrl = new byte[modelFrame.Length + labelFrame.Length + ledFrame.Length];
        modelFrame.CopyTo(combinedCtrl, 0);
        labelFrame.CopyTo(combinedCtrl, modelFrame.Length);
        ledFrame.CopyTo(combinedCtrl, modelFrame.Length + labelFrame.Length);

        // Feed in 4-byte chunks over 268-byte PRTP audio packets
        var audio = new byte[PrtpCodec.AudioPayloadSize];
        audio.AsSpan().Fill(K711AudioCodec.EncodeFromPcm16(4000));

        byte seq = 1;
        for (var offset = 0; offset < combinedCtrl.Length; offset += 4)
        {
            var chunkLen = Math.Min(4, combinedCtrl.Length - offset);
            var pkt = PrtpCodec.BuildAudioPacket(seq++, audio, combinedCtrl.AsSpan(offset, chunkLen));
            await driver.ProcessDatagramAsync(pkt, cts.Token);
        }

        var panelState = await driver.GetPanelStateAsync(cts.Token);
        Assert.Equal("TP5024", panelState.PanelModel);
        Assert.Equal("PROD-1", panelState.Keys[0].Label);
        Assert.Equal(IntercomLedState.GreenFixed, panelState.Keys[0].LedState);

        // Press key 0 via ExecuteCommandAsync -> enqueues TX PRTP key frame
        var cmdResult = await driver.ExecuteCommandAsync(
            new Command("cmd-1", device.Id, "PressKey", new Dictionary<string, object?> { ["keyIndex"] = 0 }),
            cts.Token);
        Assert.True(cmdResult.Succeeded);

        var afterPress = await driver.GetPanelStateAsync(cts.Token);
        Assert.True(afterPress.Keys[0].Pressed);

        // Poll telemetry
        var telemetry = await driver.PollParametersAsync(cts.Token);
        Assert.Contains(telemetry, p => p.Id == "rx_packet_count");
        Assert.Contains(telemetry, p => p.Id == "rx_audio_dbfs");

        // Verify TX packets were sent over FakePrtpTransport
        await Task.Delay(60, cts.Token);
        Assert.NotEmpty(transport.SentPackets);

        await driver.StopAsync(cts.Token);
        cts.Cancel();
        try { await eventSub; } catch (OperationCanceledException) { }
        Assert.NotEmpty(receivedEvents);
    }

    [Fact]
    public async Task IntercomApiEndpoints_ExposePanelStateAndSetKey()
    {
        await using var factory = new BroadcastApiFactory();
        await factory.InitializeAsync();
        using var client = factory.CreateClient();

        var devResp = await client.PostAsJsonAsync(
            "/api/config/devices",
            new DeviceConfigurationRequest(
                Id: "intercom-api-1",
                Name: "Control Intercom",
                DriverType: "Prtp",
                Host: "127.0.0.1",
                Port: 18087,
                Enabled: true,
                SettingsJson: """{"keyCount":16}"""),
            JsonOptions);
        Assert.Equal(HttpStatusCode.Created, devResp.StatusCode);

        var stateResp = await client.GetAsync("/api/devices/intercom-api-1/intercom");
        Assert.Equal(HttpStatusCode.OK, stateResp.StatusCode);

        var state = await stateResp.Content.ReadFromJsonAsync<IntercomPanelState>(JsonOptions);
        Assert.NotNull(state);
        Assert.Equal("intercom-api-1", state!.DeviceId);
        Assert.Equal(16, state.Keys.Count);

        var keyResp = await client.PostAsJsonAsync(
            "/api/devices/intercom-api-1/intercom/keys/2",
            new SetIntercomKeyRequest(Pressed: true),
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, keyResp.StatusCode);

        var updated = await keyResp.Content.ReadFromJsonAsync<IntercomPanelState>(JsonOptions);
        Assert.NotNull(updated);
        Assert.True(updated!.Keys[2].Pressed);
    }

    private sealed class FakePrtpTransport : ITransport
    {
        private readonly TaskCompletionSource _neverCancelled = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ConnectionState State { get; private set; } = ConnectionState.Disconnected;
        public event EventHandler<ConnectionState>? StateChanged;
        public ConcurrentQueue<byte[]> SentPackets { get; } = new();

        public Task ConnectAsync(CancellationToken cancellationToken = default)
        {
            State = ConnectionState.Connected;
            StateChanged?.Invoke(this, State);
            return Task.CompletedTask;
        }

        public Task DisconnectAsync(CancellationToken cancellationToken = default)
        {
            State = ConnectionState.Disconnected;
            StateChanged?.Invoke(this, State);
            return Task.CompletedTask;
        }

        public ValueTask SendAsync(ReadOnlyMemory<byte> payload, CancellationToken cancellationToken = default)
        {
            SentPackets.Enqueue(payload.ToArray());
            return ValueTask.CompletedTask;
        }

        public async ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            using var reg = cancellationToken.Register(() => _neverCancelled.TrySetCanceled(cancellationToken));
            await _neverCancelled.Task.ConfigureAwait(false);
            return 0;
        }

        public ValueTask DisposeAsync()
        {
            _neverCancelled.TrySetResult();
            return ValueTask.CompletedTask;
        }
    }
}
