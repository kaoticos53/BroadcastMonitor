using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Core;
using Broadcast.Drivers.EmberPlus;
using Broadcast.Infrastructure.Messaging;
using Broadcast.Infrastructure.Profiles;
using Broadcast.Infrastructure.Runtime;
using Broadcast.Infrastructure.Scheduling;
using Broadcast.Protocols.EmberPlus;
using Broadcast.Tests.Fakes;

namespace Broadcast.Tests;

public sealed class EmberPlusTests
{
    [Fact]
    public void S101Codec_RoundTripsEmberAndKeepAliveFrames_WithByteStuffingAndByteByByteFragmentation()
    {
        var codec = new S101Codec();
        byte[] trickyPayload = [0x01, 0xF8, 0xFD, 0xFE, 0xFF, 0x42];

        var dataFrame = S101Frame.CreateEmberData(trickyPayload);
        var keepAliveReq = S101Frame.CreateKeepAliveRequest();
        var keepAliveResp = S101Frame.CreateKeepAliveResponse();

        var encodedData = codec.Encode(dataFrame).ToArray();
        var encodedReq = codec.Encode(keepAliveReq).ToArray();
        var encodedResp = codec.Encode(keepAliveResp).ToArray();

        // Corrupt a single payload byte inside an extra frame to ensure CRC rejection.
        var corrupted = encodedData.ToArray();
        corrupted[4] ^= 0x01;

        var stream = new List<byte>();
        stream.AddRange(encodedData);
        stream.AddRange(corrupted);
        stream.AddRange(encodedReq);
        stream.AddRange(encodedResp);

        var pending = new List<byte>();
        var decoded = new List<S101Frame>();
        foreach (var b in stream)
        {
            pending.Add(b);
            var mem = new ReadOnlyMemory<byte>(pending.ToArray());
            while (codec.TryDecode(ref mem, out var frame))
            {
                Assert.NotNull(frame);
                decoded.Add(frame!);
            }

            pending = mem.ToArray().ToList();
        }

        Assert.Equal(3, decoded.Count);
        Assert.Equal(S101Command.EmberPacket, decoded[0].Command);
        Assert.Equal(S101Constants.DtdGlow, decoded[0].Dtd);
        Assert.Equal(trickyPayload, decoded[0].Payload.ToArray());
        Assert.Equal(S101Command.KeepAliveRequest, decoded[1].Command);
        Assert.Equal(S101Command.KeepAliveResponse, decoded[2].Command);
    }

    [Fact]
    public void GlowCodec_EncodesGetDirectory_AndRoundTripsNodesAndParameters()
    {
        var getDir = GlowCodec.EncodeGetDirectory();
        Assert.False(getDir.IsEmpty);
        // RootElementCollection = Application 11 constructed = 0x6B
        Assert.Equal(0x6B, getDir.Span[0]);

        var packet = new GlowTreePacket(
            Nodes:
            [
                new GlowNodeInfo([1, 2], "Mixer", "Audio Mixer Root", IsOnline: true)
            ],
            Parameters:
            [
                new GlowParameterInfo([1, 2, 1], "fader1", "Fader 1 Gain", -6.5),
                new GlowParameterInfo([1, 2, 2], "mute1", "Channel 1 Mute", true),
                new GlowParameterInfo([1, 2, 3], "preset", "Active Preset", 4L),
                new GlowParameterInfo([1, 2, 4], "label", "Channel Label", "CAM 1 MIC")
            ]);

        var encoded = GlowCodec.EncodeTreePacket(packet);
        var decoded = GlowCodec.DecodeTreePacket(encoded);

        Assert.Single(decoded.Nodes);
        Assert.Equal([1, 2], decoded.Nodes[0].Path);
        Assert.Equal("Mixer", decoded.Nodes[0].Identifier);
        Assert.True(decoded.Nodes[0].IsOnline);

        Assert.Equal(4, decoded.Parameters.Count);
        Assert.Equal(-6.5, (double)decoded.Parameters[0].Value!, 4);
        Assert.Equal(true, decoded.Parameters[1].Value);
        Assert.Equal(4L, decoded.Parameters[2].Value);
        Assert.Equal("CAM 1 MIC", decoded.Parameters[3].Value);
    }

    [Fact]
    public void GlowCodec_DecodesIndefiniteLengthBer()
    {
        // RootElementCollection (6B 80) -> [0] (A0 80) -> QualifiedParameter (69 80)
        //   -> [0] path 1.5 (A0 04 0D 02 01 05)
        //   -> [1] SET (A1 80 31 80 [0] "gain" [2] 42 -> 00 00 00 00) -> 00 00 00 00 00 00
        byte[] indefinite =
        [
            0x6B, 0x80,
                0xA0, 0x80,
                    0x69, 0x80,
                        0xA0, 0x04, 0x0D, 0x02, 0x01, 0x05,
                        0xA1, 0x80,
                            0x31, 0x80,
                                0xA0, 0x06, 0x0C, 0x04, (byte)'g', (byte)'a', (byte)'i', (byte)'n',
                                0xA2, 0x03, 0x02, 0x01, 42,
                            0x00, 0x00,
                        0x00, 0x00,
                    0x00, 0x00,
                0x00, 0x00,
            0x00, 0x00
        ];

        var decoded = GlowCodec.DecodeTreePacket(indefinite);
        Assert.Single(decoded.Parameters);
        Assert.Equal([1, 5], decoded.Parameters[0].Path);
        Assert.Equal("gain", decoded.Parameters[0].Identifier);
        Assert.Equal(42L, decoded.Parameters[0].Value);
    }

    [Fact]
    public async Task EmberPlusDriver_RespectsIsp_RepliesToKeepAlive_AndPublishesGlowParameters()
    {
        using var eventBus = new InMemoryEventBus();
        var paramEvents = new List<ParameterChangedEvent>();
        using var subCts = new CancellationTokenSource();
        var collector = Task.Run(async () =>
        {
            await foreach (var ev in eventBus.SubscribeAllAsync(subCts.Token))
            {
                if (ev is ParameterChangedEvent pe)
                {
                    lock (paramEvents)
                    {
                        paramEvents.Add(pe);
                    }
                }
            }
        });

        var sentFrames = new List<S101Frame>();
        var codec = new S101Codec();
        await using var transport = new FakeTransport();
        transport.OnSendAsync = (bytes, _) =>
        {
            var mem = new ReadOnlyMemory<byte>(bytes);
            while (codec.TryDecode(ref mem, out var frame))
            {
                if (frame is not null)
                {
                    lock (sentFrames)
                    {
                        sentFrames.Add(frame);
                    }
                }
            }

            return Task.CompletedTask;
        };

        var device = new Device("emb-1", "Lawo MC2", "EmberPlusDevice", "EmberPlus", "127.0.0.1:9000");
        await using var driver = new EmberPlusDriver(device, transport, eventBus);

        // ISP checks (upcast to avoid CS0184).
        IDeviceDriver asDriver = driver;
        Assert.True(asDriver is ITelemetryProvider);
        Assert.False(asDriver is IRouterControl);
        Assert.False(asDriver is IAlarmSource);
        Assert.False(asDriver is IMediaRecorderControl);
        Assert.False(asDriver is ITallyDisplay);
        Assert.False(asDriver is ISwitcherControl);

        await driver.StartAsync();
        lock (sentFrames)
        {
            Assert.Contains(sentFrames, f => f.Command == S101Command.EmberPacket);
        }

        // Send KeepAliveRequest -> expect KeepAliveResponse.
        transport.EnqueueIncoming(codec.Encode(S101Frame.CreateKeepAliveRequest()).ToArray());

        // Send Glow tree packet -> expect ParameterChangedEvent.
        var glow = GlowCodec.EncodeTreePacket(new GlowTreePacket(
            [],
            [new GlowParameterInfo([1, 1], "master_gain", "Master Gain", 0L)]));
        transport.EnqueueIncoming(codec.Encode(S101Frame.CreateEmberData(glow)).ToArray());

        var deadline = DateTimeOffset.UtcNow.AddSeconds(3);
        while (DateTimeOffset.UtcNow < deadline)
        {
            bool gotKa, gotParam;
            lock (sentFrames) { gotKa = sentFrames.Any(f => f.Command == S101Command.KeepAliveResponse); }
            lock (paramEvents) { gotParam = paramEvents.Any(e => e.Parameter.Id == "1.1" && Equals(e.Parameter.Value, 0L)); }
            if (gotKa && gotParam)
            {
                break;
            }

            await Task.Delay(20);
        }

        lock (sentFrames) { Assert.Contains(sentFrames, f => f.Command == S101Command.KeepAliveResponse); }
        var polled = await driver.PollParametersAsync();
        Assert.Contains(polled, p => p.Id == "1.1" && p.Name == "Master Gain");

        await subCts.CancelAsync();
        try { await collector; } catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task DriverFactory_SupportsEmberPlus()
    {
        using var eventBus = new InMemoryEventBus();
        await using var scheduler = new PollingScheduler();
        var loader = new SnmpProfileLoader();
        var factory = new DriverFactory(eventBus, scheduler, loader, new DriverFactoryOptions(Path.GetTempPath()));

        Assert.Contains("EmberPlus", factory.SupportedDriverTypes);
        var created = factory.Create(new DeviceConfiguration("emb-f1", "Ember 1", "EmberPlus", "127.0.0.1", 0));
        Assert.True(created is ITelemetryProvider);
    }
}
