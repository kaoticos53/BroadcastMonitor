using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Broadcast.Core;
using Broadcast.Protocols.Prtp;
using Broadcast.Simulators.Profiles;

namespace Broadcast.Simulators;

/// <summary>
/// Simulated Kroma/AEQ PRTP matrix/master endpoint (UDP 8087) for Twin/Simulator parity.
/// Streams 268-byte PRTP K.711 audio packets every 30 ms and exchanges in-band PRTP control frames.
/// </summary>
public sealed class PrtpUdpSimulator : IAsyncDisposable
{
    private static readonly string[] DefaultKeyLabels =
    [
        "PROD", "DIR", "CAM-1", "CAM-2", "CAM-3", "CAM-4", "ENG", "AUDIO",
        "MCR", "PLAYOUT", "GRAPH", "FLOOR", "IFB-1", "IFB-2", "AUX-1", "AUX-2",
        "TIE-1", "TIE-2", "STAGE", "STUDIO", "CH-21", "CH-22", "CH-23", "ALL-CALL"
    ];

    private readonly IPAddress _bindAddress;
    private readonly PrtpProfileOptions _options;
    private readonly PrtpCodec _codec = new();
    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);
    private readonly object _stateLock = new();
    private readonly ConcurrentQueue<byte> _txControlQueue = new();
    private readonly string[] _labels;
    private readonly bool[] _pressed;
    private readonly IntercomLedState[] _leds;

    private int _boundPort;
    private UdpClient? _udpClient;
    private IPEndPoint? _lastClient;
    private CancellationTokenSource? _loopCts;
    private Task? _rxLoopTask;
    private Task? _txLoopTask;
    private byte _txSequence;
    private double _tonePhase;
    private bool _toneActive;
    private int _disposed;

    public PrtpUdpSimulator(
        PrtpProfileOptions options,
        int port = PrtpCodec.DefaultPort,
        IPAddress? bindAddress = null,
        FaultInjectionOptions? faults = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (port is < 0 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port), "Port must be between 0 and 65535.");
        }

        _options = options;
        _boundPort = port;
        _bindAddress = bindAddress ?? IPAddress.Loopback;
        Faults = new FaultInjector(faults);

        var keyCount = Math.Clamp(options.KeyCount, 4, 64);
        _labels = new string[keyCount];
        _pressed = new bool[keyCount];
        _leds = new IntercomLedState[keyCount];

        for (var i = 0; i < keyCount; i++)
        {
            _labels[i] = options.KeyLabels is not null && options.KeyLabels.TryGetValue(i, out var custom)
                ? custom
                : (i < DefaultKeyLabels.Length ? DefaultKeyLabels[i] : $"KEY-{i + 1}");
            _leds[i] = i == 0 ? IntercomLedState.GreenFixed : IntercomLedState.Off;
        }
    }

    public int Port => _boundPort;
    public IPAddress BindAddress => _bindAddress;
    public bool IsListening => _udpClient is not null;
    public int ConnectedClientCount => _lastClient is not null ? 1 : 0;
    public ProtocolWireLog WireLog { get; } = new();
    public FaultInjector Faults { get; }

    public async Task StartListeningAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        await _lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_udpClient is not null)
            {
                return;
            }

            _udpClient = new UdpClient(new IPEndPoint(_bindAddress, _boundPort));
            _boundPort = ((IPEndPoint)_udpClient.Client.LocalEndPoint!).Port;
            _loopCts = new CancellationTokenSource();
            _rxLoopTask = Task.Run(() => RunReceiveLoopAsync(_loopCts.Token), CancellationToken.None);
            _txLoopTask = Task.Run(() => RunTxLoopAsync(_loopCts.Token), CancellationToken.None);
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public async Task StopListeningAndDropClientsAsync(CancellationToken cancellationToken = default)
    {
        await _lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var cts = Interlocked.Exchange(ref _loopCts, null);
            if (cts is not null)
            {
                await cts.CancelAsync().ConfigureAwait(false);
                cts.Dispose();
            }

            _udpClient?.Dispose();
            _udpClient = null;
            _lastClient = null;

            if (_rxLoopTask is not null)
            {
                try { await _rxLoopTask.ConfigureAwait(false); } catch { }
                _rxLoopTask = null;
            }

            if (_txLoopTask is not null)
            {
                try { await _txLoopTask.ConfigureAwait(false); } catch { }
                _txLoopTask = null;
            }
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public object GetStateSnapshot()
    {
        lock (_stateLock)
        {
            return new
            {
                model = _options.ModelName,
                keyCount = _labels.Length,
                toneActive = _toneActive,
                keys = Enumerable.Range(0, _labels.Length).Select(i => new
                {
                    index = i,
                    label = _labels[i],
                    pressed = _pressed[i],
                    ledState = _leds[i].ToString()
                }).ToArray()
            };
        }
    }

    public Task TriggerCallAsync(int keyIndex, IntercomLedState ledState, string? label = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_stateLock)
        {
            if (keyIndex >= 0 && keyIndex < _leds.Length)
            {
                _leds[keyIndex] = ledState;
                if (!string.IsNullOrWhiteSpace(label))
                {
                    _labels[keyIndex] = label.Trim();
                    EnqueueLabelFrame(keyIndex, _labels[keyIndex]);
                }
                EnqueueLedFrames();
                _toneActive = ledState is IntercomLedState.RedFixed or IntercomLedState.RedBlink or IntercomLedState.GreenBlink;
            }
        }
        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        await StopListeningAndDropClientsAsync().ConfigureAwait(false);
        _lifecycleLock.Dispose();
    }

    private async Task RunReceiveLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _udpClient is { } udp)
        {
            try
            {
                var result = await udp.ReceiveAsync(ct).ConfigureAwait(false);
                var isNewClient = _lastClient is null || !_lastClient.Equals(result.RemoteEndPoint);
                _lastClient = result.RemoteEndPoint;

                if (isNewClient)
                {
                    EnqueueIdentityAndSnapshot();
                }

                if (_codec.TryDecode(result.Buffer, out var pkt, out _) && !pkt.ControlBytes.IsEmpty)
                {
                    var frames = _codec.FeedControlBytes(pkt.ControlBytes.Span);
                    foreach (var frame in frames)
                    {
                        HandleRxFrame(frame);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException)
            {
                if (ct.IsCancellationRequested) break;
            }
        }
    }

    private async Task RunTxLoopAsync(CancellationToken ct)
    {
        var ctrlChunk = new byte[4];
        var pcm = new short[K711AudioCodec.FrameSamples];
        var k711 = new byte[PrtpCodec.AudioPayloadSize];
        var pingCounter = 0;

        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(30));
        while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
        {
            if (_udpClient is not { } udp || _lastClient is not { } remote)
            {
                continue;
            }

            if (Faults.ExtraLatencyMs > 0)
            {
                await Task.Delay(Faults.ExtraLatencyMs, ct).ConfigureAwait(false);
            }

            pingCounter++;
            if (pingCounter % 33 == 0)
            {
                EnqueueControlBytes(PrtpCodec.BuildSingleByteFrame(PrtpMessageType.Ping));
            }

            var ctrlLen = 0;
            while (ctrlLen < 4 && _txControlQueue.TryDequeue(out var b))
            {
                ctrlChunk[ctrlLen++] = b;
            }

            bool tone;
            lock (_stateLock)
            {
                tone = _toneActive || _pressed.Any(p => p);
            }

            if (tone)
            {
                const double freq = 440.0;
                const double step = 2.0 * Math.PI * freq / K711AudioCodec.SampleRateHz;
                for (var i = 0; i < K711AudioCodec.FrameSamples; i++)
                {
                    pcm[i] = (short)(Math.Sin(_tonePhase) * 8000);
                    _tonePhase += step;
                    if (_tonePhase > 2.0 * Math.PI) _tonePhase -= 2.0 * Math.PI;
                }
            }
            else
            {
                Array.Clear(pcm);
            }

            K711AudioCodec.EncodeFrameFromPcm16(pcm, k711);
            var datagram = PrtpCodec.BuildAudioPacket(_txSequence++, k711, ctrlChunk.AsSpan(0, ctrlLen));

            try
            {
                await udp.SendAsync(datagram, remote, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                // Ignore transient UDP send errors
            }
        }
    }

    private void HandleRxFrame(PrtpControlFrame frame)
    {
        switch (frame.MessageType)
        {
            case PrtpMessageType.Sync:
                EnqueueControlBytes(PrtpCodec.BuildSingleByteFrame(PrtpMessageType.Ack));
                EnqueueIdentityAndSnapshot();
                break;

            case PrtpMessageType.Ping:
                EnqueueControlBytes(PrtpCodec.BuildSingleByteFrame(PrtpMessageType.Ack));
                break;

            case PrtpMessageType.Info:
            {
                var span = frame.Payload.Span;
                if (span.Length >= 3)
                {
                    var stateByte = span[2];
                    var keyIndex = stateByte & 0x7F;
                    var pressed = (stateByte & 0x80) != 0;
                    lock (_stateLock)
                    {
                        if (keyIndex < _pressed.Length)
                        {
                            _pressed[keyIndex] = pressed;
                            _leds[keyIndex] = pressed ? IntercomLedState.RedFixed : IntercomLedState.GreenFixed;
                            _toneActive = _pressed.Any(p => p);
                            EnqueueLedFrames();
                        }
                    }
                }
                break;
            }
        }
    }

    private void EnqueueIdentityAndSnapshot()
    {
        lock (_stateLock)
        {
            var modelBytes = Encoding.ASCII.GetBytes(_options.ModelName);
            var idPayload = new byte[3 + modelBytes.Length];
            idPayload[0] = (byte)PrtpMessageType.Info;
            idPayload[1] = 0x00;
            idPayload[2] = (byte)PrtpInfoSubtype.Identity;
            modelBytes.CopyTo(idPayload, 3);
            EnqueueControlBytes(PrtpCodec.BuildControlFrame(idPayload));

            for (var i = 0; i < Math.Min(_labels.Length, 15); i++)
            {
                EnqueueLabelFrame(i, _labels[i]);
            }

            EnqueueLedFrames();
        }
    }

    private void EnqueueLabelFrame(int keyIndex, string label)
    {
        var ascii = Encoding.ASCII.GetBytes(label.Length > 10 ? label[..10] : label);
        var payload = new byte[4 + ascii.Length];
        payload[0] = (byte)PrtpMessageType.Info;
        payload[1] = 0x00;
        payload[2] = (byte)((byte)PrtpInfoSubtype.LabelUpdate | Math.Min(15, ascii.Length + 1));
        payload[3] = (byte)keyIndex;
        ascii.CopyTo(payload, 4);
        EnqueueControlBytes(PrtpCodec.BuildControlFrame(payload));
    }

    private void EnqueueLedFrames()
    {
        var groupCount = Math.Min(8, (_leds.Length + 7) / 8);
        EnqueueLedGroup(PrtpInfoSubtype.LedGreenFixed, IntercomLedState.GreenFixed, groupCount);
        EnqueueLedGroup(PrtpInfoSubtype.LedRedFixed, IntercomLedState.RedFixed, groupCount);
        EnqueueLedGroup(PrtpInfoSubtype.LedGreenBlink, IntercomLedState.GreenBlink, groupCount);
        EnqueueLedGroup(PrtpInfoSubtype.LedRedBlink, IntercomLedState.RedBlink, groupCount);
    }

    private void EnqueueLedGroup(PrtpInfoSubtype subtype, IntercomLedState state, int groupCount)
    {
        var payload = new byte[3 + groupCount];
        payload[0] = (byte)PrtpMessageType.Info;
        payload[1] = 0x00;
        payload[2] = (byte)((byte)subtype | groupCount);
        for (var i = 0; i < _leds.Length && i < groupCount * 8; i++)
        {
            if (_leds[i] == state)
            {
                payload[3 + (i / 8)] |= (byte)(1 << (i % 8));
            }
        }
        EnqueueControlBytes(PrtpCodec.BuildControlFrame(payload));
    }

    private void EnqueueControlBytes(byte[] bytes)
    {
        foreach (var b in bytes)
        {
            _txControlQueue.Enqueue(b);
        }
    }
}
