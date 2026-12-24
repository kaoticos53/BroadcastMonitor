using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Core;
using Broadcast.Protocols.Prtp;

namespace Broadcast.Drivers.Prtp;

public sealed class PrtpIntercomDriver : IDeviceDriver, IIntercomPanelControl, ITelemetryProvider
{
    public const string ConnectionLostAlarmCode = "CONNECTION_LOST";
    public static readonly TimeSpan DefaultTxInterval = TimeSpan.FromMilliseconds(30);
    public static readonly TimeSpan DefaultReconnectDelay = TimeSpan.FromMilliseconds(500);

    private readonly ITransport _transport;
    private readonly IEventBus _eventBus;
    private readonly PrtpCodec _codec;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _txInterval;
    private readonly TimeSpan _reconnectDelay;
    private readonly int _defaultKeyCount;

    private readonly object _stateLock = new();
    private readonly ConcurrentQueue<byte> _txControlQueue = new();
    private readonly ConcurrentDictionary<Guid, Channel<ReadOnlyMemory<byte>>> _audioSubscribers = new();
    private readonly byte[] _silenceFrame = new byte[K711AudioCodec.FrameSamples];

    private Device _device;
    private IntercomPanelState _state;
    private ConnectionState _lastConnectionState;
    private Alarm? _connectionLostAlarm;
    private bool _syncSentOnPing;
    private byte _txSequence;
    private long _rxPacketCount;
    private double _lastRxDbfs = -96.0;
    private CancellationTokenSource? _loopCts;
    private Task? _readLoopTask;
    private Task? _txLoopTask;
    private int _disposed;

    public PrtpIntercomDriver(
        Device device,
        ITransport transport,
        IEventBus eventBus,
        int defaultKeyCount = 24,
        PrtpCodec? codec = null,
        TimeProvider? timeProvider = null,
        TimeSpan? txInterval = null,
        TimeSpan? reconnectDelay = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(eventBus);

        _device = device;
        _transport = transport;
        _eventBus = eventBus;
        _defaultKeyCount = Math.Clamp(defaultKeyCount, 4, 64);
        _codec = codec ?? new PrtpCodec();
        _timeProvider = timeProvider ?? TimeProvider.System;
        _txInterval = txInterval ?? DefaultTxInterval;
        _reconnectDelay = reconnectDelay ?? DefaultReconnectDelay;
        _lastConnectionState = transport.State;

        var initialKeys = Enumerable.Range(0, _defaultKeyCount)
            .Select(i => new IntercomKeyState(i, $"KEY {i + 1}"))
            .ToArray();

        _state = new IntercomPanelState(
            DeviceId: device.Id,
            PanelName: device.Name,
            PanelModel: "Kroma/AEQ PRTP",
            KeyCount: _defaultKeyCount,
            Keys: initialKeys,
            AudioStreamActive: false,
            RxAudioLevelDbfs: -96.0,
            UpdatedAt: _timeProvider.GetUtcNow());

        // Pre-fill K.711 silence (encoded 0)
        var encodedZero = K711AudioCodec.EncodeFromPcm16(0);
        Array.Fill(_silenceFrame, encodedZero);

        _transport.StateChanged += OnTransportStateChanged;
    }

    public Device Device
    {
        get
        {
            lock (_stateLock)
            {
                return _device;
            }
        }
    }

    public ConnectionState ConnectionState => _transport.State;

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);

        await _transport.ConnectAsync(cancellationToken).ConfigureAwait(false);
        await PublishCurrentConnectionStateAsync(cancellationToken).ConfigureAwait(false);

        // Enqueue initial SYNC so the matrix/master knows we are alive.
        EnqueueControlBytes(PrtpCodec.BuildSingleByteFrame(PrtpMessageType.Sync));
        _syncSentOnPing = true;

        _loopCts = new CancellationTokenSource();
        _readLoopTask = Task.Run(() => RunReadLoopAsync(_loopCts.Token), CancellationToken.None);
        _txLoopTask = Task.Run(() => RunTxLoopAsync(_loopCts.Token), CancellationToken.None);
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        _transport.StateChanged -= OnTransportStateChanged;

        var cts = Interlocked.Exchange(ref _loopCts, null);
        if (cts is not null)
        {
            await cts.CancelAsync().ConfigureAwait(false);
            cts.Dispose();
        }

        if (_readLoopTask is not null)
        {
            try { await _readLoopTask.ConfigureAwait(false); } catch (OperationCanceledException) { }
        }

        if (_txLoopTask is not null)
        {
            try { await _txLoopTask.ConfigureAwait(false); } catch (OperationCanceledException) { }
        }

        foreach (var ch in _audioSubscribers.Values)
        {
            ch.Writer.TryComplete();
        }
        _audioSubscribers.Clear();

        await _transport.DisconnectAsync(cancellationToken).ConfigureAwait(false);
    }

    public ValueTask DisposeAsync() => new(StopAsync());

    public async Task<CommandResult> ExecuteCommandAsync(Command command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();

        if (string.Equals(command.Action, "SetKey", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(command.Action, "PressKey", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(command.Action, "ReleaseKey", StringComparison.OrdinalIgnoreCase))
        {
            var keyIndex = 0;
            if (command.Arguments is not null &&
                command.Arguments.TryGetValue("keyIndex", out var rawIndex) &&
                int.TryParse(rawIndex?.ToString(), out var parsedIndex))
            {
                keyIndex = parsedIndex;
            }
            else if (command.Arguments is not null &&
                     command.Arguments.TryGetValue("key", out var rawKey) &&
                     int.TryParse(rawKey?.ToString(), out var parsedKey))
            {
                keyIndex = parsedKey;
            }

            var pressed = string.Equals(command.Action, "PressKey", StringComparison.OrdinalIgnoreCase);
            if (!pressed &&
                command.Arguments is not null &&
                command.Arguments.TryGetValue("pressed", out var rawPressed) &&
                rawPressed is not null)
            {
                if (rawPressed is bool b)
                {
                    pressed = b;
                }
                else if (bool.TryParse(rawPressed.ToString(), out var parsedPressed))
                {
                    pressed = parsedPressed;
                }
            }

            await SetKeyAsync(keyIndex, pressed, cancellationToken).ConfigureAwait(false);
            return new CommandResult(command.Id, Succeeded: true, Message: $"Key {keyIndex} {(pressed ? "pressed" : "released")}");
        }

        return new CommandResult(command.Id, Succeeded: false, Message: $"Unsupported PRTP command '{command.Action}'.");
    }

    public Task<IntercomPanelState> GetPanelStateAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_stateLock)
        {
            return Task.FromResult(_state);
        }
    }

    public async Task<IntercomPanelState> SetKeyAsync(
        int keyIndex,
        bool pressed,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        IntercomPanelState updated;
        IntercomPanelState previous;
        lock (_stateLock)
        {
            if (keyIndex < 0 || keyIndex >= _state.Keys.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(keyIndex), $"Key index must be between 0 and {_state.Keys.Count - 1}.");
            }

            previous = _state;
            var keys = _state.Keys.ToArray();
            keys[keyIndex] = keys[keyIndex] with { Pressed = pressed };
            updated = _state with { Keys = keys, UpdatedAt = _timeProvider.GetUtcNow() };
            _state = updated;
        }

        EnqueueControlBytes(PrtpCodec.BuildKeyEventFrame(keyIndex, pressed));
        await SendTxAudioPacketAsync(cancellationToken).ConfigureAwait(false);

        await _eventBus.PublishAsync(
                new IntercomStateChangedEvent(Device.Id, updated, updated.UpdatedAt ?? _timeProvider.GetUtcNow(), previous),
                cancellationToken)
            .ConfigureAwait(false);

        return updated;
    }

    public async IAsyncEnumerable<ReadOnlyMemory<byte>> SubscribeAudioAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var id = Guid.NewGuid();
        var channel = Channel.CreateBounded<ReadOnlyMemory<byte>>(new BoundedChannelOptions(32)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        });

        _audioSubscribers[id] = channel;
        try
        {
            await foreach (var chunk in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                yield return chunk;
            }
        }
        finally
        {
            _audioSubscribers.TryRemove(id, out _);
            channel.Writer.TryComplete();
        }
    }

    public Task<IReadOnlyList<Parameter>> PollParametersAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var now = _timeProvider.GetUtcNow();
        var id = Device.Id;
        double dbfs;
        long pkts;
        string model;
        lock (_stateLock)
        {
            dbfs = _lastRxDbfs;
            pkts = _rxPacketCount;
            model = _state.PanelModel;
        }

        IReadOnlyList<Parameter> list =
        [
            new Parameter(id, "rx_audio_dbfs", "RX Audio Level", dbfs, now, "dBFS", IsValid: true, Category: "Audio"),
            new Parameter(id, "rx_packet_count", "PRTP RX Packets", pkts, now, "pkts", IsValid: true, Category: "Network"),
            new Parameter(id, "panel_model", "Panel Model", model, now, null, IsValid: true, Category: "Identity")
        ];
        return Task.FromResult(list);
    }

    public async Task ProcessDatagramAsync(ReadOnlyMemory<byte> datagram, CancellationToken cancellationToken)
    {
        if (!_codec.TryDecode(datagram.Span, out var packet, out _))
        {
            return;
        }

        // 1. Decode K.711 audio payload -> PCM16 LE bytes & dBFS level.
        Span<short> pcm16 = stackalloc short[K711AudioCodec.FrameSamples];
        K711AudioCodec.DecodeFrameToPcm16(packet.AudioPayload.Span, pcm16);
        var dbfs = K711AudioCodec.ComputeRmsDbfs(pcm16);

        var pcmBytes = new byte[K711AudioCodec.FrameSamples * sizeof(short)];
        for (var i = 0; i < K711AudioCodec.FrameSamples; i++)
        {
            pcmBytes[i * 2] = (byte)(pcm16[i] & 0xFF);
            pcmBytes[i * 2 + 1] = (byte)((pcm16[i] >> 8) & 0xFF);
        }

        foreach (var ch in _audioSubscribers.Values)
        {
            ch.Writer.TryWrite(pcmBytes);
        }

        var stateChanged = false;
        IntercomPanelState? prevState = null;
        IntercomPanelState? nextState = null;
        var now = _timeProvider.GetUtcNow();

        lock (_stateLock)
        {
            _rxPacketCount += 1;
            _lastRxDbfs = dbfs;
            if (!_state.AudioStreamActive || Math.Abs((_state.RxAudioLevelDbfs ?? -96.0) - dbfs) >= 0.5)
            {
                prevState = _state;
                _state = _state with
                {
                    AudioStreamActive = true,
                    RxAudioLevelDbfs = dbfs,
                    UpdatedAt = now
                };
                nextState = _state;
                stateChanged = true;
            }
        }

        // 2. Process in-band PRTP control bytes if present.
        if (!packet.ControlBytes.IsEmpty)
        {
            var frames = _codec.FeedControlBytes(packet.ControlBytes.Span);
            foreach (var frame in frames)
            {
                var frameChanged = HandleControlFrame(frame, now, out var pState, out var nState);
                if (frameChanged)
                {
                    prevState = pState;
                    nextState = nState;
                    stateChanged = true;
                }
            }
        }

        if (stateChanged && nextState is not null)
        {
            await _eventBus.PublishAsync(
                    new IntercomStateChangedEvent(Device.Id, nextState, now, prevState),
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private bool HandleControlFrame(
        PrtpControlFrame frame,
        DateTimeOffset now,
        out IntercomPanelState? prevState,
        out IntercomPanelState? nextState)
    {
        prevState = null;
        nextState = null;

        switch (frame.MessageType)
        {
            case PrtpMessageType.Ping:
                EnqueueControlBytes(PrtpCodec.BuildSingleByteFrame(PrtpMessageType.Ack));
                if (!_syncSentOnPing)
                {
                    _syncSentOnPing = true;
                    EnqueueControlBytes(PrtpCodec.BuildSingleByteFrame(PrtpMessageType.Sync));
                }
                return false;

            case PrtpMessageType.Command:
                EnqueueControlBytes(PrtpCodec.BuildSingleByteFrame(PrtpMessageType.Ack));
                return false;

            case PrtpMessageType.Info:
                return ApplyInfoFrame(frame.Payload.Span, now, out prevState, out nextState);

            default:
                return false;
        }
    }

    private bool ApplyInfoFrame(
        ReadOnlySpan<byte> payload,
        DateTimeOffset now,
        out IntercomPanelState? prevState,
        out IntercomPanelState? nextState)
    {
        prevState = null;
        nextState = null;
        if (payload.Length < 3)
        {
            return false;
        }

        var headerByte = payload[2];
        var subtype = (PrtpInfoSubtype)(headerByte & 0xF0);
        var nibble = headerByte & 0x0F;

        lock (_stateLock)
        {
            prevState = _state;
            var keys = _state.Keys.ToArray();
            var model = _state.PanelModel;
            var changed = false;

            switch (subtype)
            {
                case PrtpInfoSubtype.KeyBitmap:
                {
                    var groupCount = Math.Min(nibble, payload.Length - 3);
                    for (var g = 0; g < groupCount; g++)
                    {
                        var mask = payload[3 + g];
                        for (var bit = 0; bit < 8; bit++)
                        {
                            var idx = g * 8 + bit;
                            if (idx >= keys.Length) break;
                            var pressed = (mask & (1 << bit)) != 0;
                            if (keys[idx].Pressed != pressed)
                            {
                                keys[idx] = keys[idx] with { Pressed = pressed };
                                changed = true;
                            }
                        }
                    }
                    break;
                }

                case PrtpInfoSubtype.LedGreenFixed:
                case PrtpInfoSubtype.LedRedFixed:
                case PrtpInfoSubtype.LedGreenBlink:
                case PrtpInfoSubtype.LedRedBlink:
                {
                    var targetLed = subtype switch
                    {
                        PrtpInfoSubtype.LedGreenFixed => IntercomLedState.GreenFixed,
                        PrtpInfoSubtype.LedRedFixed => IntercomLedState.RedFixed,
                        PrtpInfoSubtype.LedGreenBlink => IntercomLedState.GreenBlink,
                        PrtpInfoSubtype.LedRedBlink => IntercomLedState.RedBlink,
                        _ => IntercomLedState.Off
                    };
                    var groupCount = Math.Min(nibble, payload.Length - 3);
                    for (var g = 0; g < groupCount; g++)
                    {
                        var mask = payload[3 + g];
                        for (var bit = 0; bit < 8; bit++)
                        {
                            var idx = g * 8 + bit;
                            if (idx >= keys.Length) break;
                            var active = (mask & (1 << bit)) != 0;
                            if (active && keys[idx].LedState != targetLed)
                            {
                                keys[idx] = keys[idx] with { LedState = targetLed };
                                changed = true;
                            }
                            else if (!active && keys[idx].LedState == targetLed)
                            {
                                keys[idx] = keys[idx] with { LedState = IntercomLedState.Off };
                                changed = true;
                            }
                        }
                    }
                    break;
                }

                case PrtpInfoSubtype.LabelUpdate:
                {
                    if (payload.Length >= 4)
                    {
                        var keyIndex = payload[3];
                        var textLen = Math.Max(0, Math.Min(nibble - 1, payload.Length - 4));
                        if (keyIndex < keys.Length && textLen > 0)
                        {
                            var label = PrtpCodec.DecodeAsciiLabel(payload.Slice(4, textLen));
                            if (!string.IsNullOrEmpty(label) && !string.Equals(keys[keyIndex].Label, label, StringComparison.Ordinal))
                            {
                                keys[keyIndex] = keys[keyIndex] with { Label = label };
                                changed = true;
                            }
                        }
                    }
                    break;
                }

                case PrtpInfoSubtype.Identity:
                {
                    var identityText = PrtpCodec.DecodeAsciiLabel(payload[3..]);
                    if (!string.IsNullOrWhiteSpace(identityText) && !string.Equals(model, identityText, StringComparison.Ordinal))
                    {
                        model = identityText;
                        changed = true;
                    }
                    break;
                }
            }

            if (!changed)
            {
                return false;
            }

            _state = _state with { Keys = keys, PanelModel = model, UpdatedAt = now };
            nextState = _state;
            return true;
        }
    }

    private void EnqueueControlBytes(byte[] bytes)
    {
        foreach (var b in bytes)
        {
            _txControlQueue.Enqueue(b);
        }
    }

    private async Task SendTxAudioPacketAsync(CancellationToken cancellationToken)
    {
        if (_transport.State != ConnectionState.Connected)
        {
            return;
        }

        Span<byte> ctrl = stackalloc byte[4];
        var ctrlLen = 0;
        while (ctrlLen < 4 && _txControlQueue.TryDequeue(out var b))
        {
            ctrl[ctrlLen++] = b;
        }

        var packet = PrtpCodec.BuildAudioPacket(_txSequence++, _silenceFrame, ctrl[..ctrlLen]);
        await _transport.SendAsync(packet, cancellationToken).ConfigureAwait(false);
    }

    private async Task RunReadLoopAsync(CancellationToken cancellationToken)
    {
        var buffer = new byte[2048];
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var read = await _transport.ReceiveAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (read > 0)
                {
                    await ProcessDatagramAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (TimeoutException)
            {
                // Idle UDP read timeout; keep listening.
            }
            catch (Exception ex)
            {
                await RaiseConnectionLostAsync(ex.Message, cancellationToken).ConfigureAwait(false);
                await Task.Delay(_reconnectDelay, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task RunTxLoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(_txInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                try
                {
                    await SendTxAudioPacketAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch
                {
                    // Transient send errors handled by read loop / transport state.
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
    }

    private void OnTransportStateChanged(object? sender, ConnectionState state)
    {
        if (Volatile.Read(ref _disposed) == 1)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            await PublishConnectionStateTransitionAsync(state, CancellationToken.None).ConfigureAwait(false);
            if (state == ConnectionState.Connected)
            {
                await ClearConnectionLostAsync(CancellationToken.None).ConfigureAwait(false);
            }
            else if (state is ConnectionState.Disconnected or ConnectionState.Faulted)
            {
                await RaiseConnectionLostAsync($"Transport state changed to {state}.", CancellationToken.None)
                    .ConfigureAwait(false);
            }
        });
    }

    private async Task PublishCurrentConnectionStateAsync(CancellationToken cancellationToken) =>
        await PublishConnectionStateTransitionAsync(_transport.State, cancellationToken).ConfigureAwait(false);

    private async Task PublishConnectionStateTransitionAsync(ConnectionState current, CancellationToken cancellationToken)
    {
        ConnectionState previous;
        lock (_stateLock)
        {
            previous = _lastConnectionState;
            if (previous == current)
            {
                return;
            }
            _lastConnectionState = current;
            _device = _device with { ConnectionState = current };
        }

        await _eventBus.PublishAsync(
                new ConnectionStateChangedEvent(Device.Id, previous, current, _timeProvider.GetUtcNow()),
                cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task RaiseConnectionLostAsync(string reason, CancellationToken cancellationToken)
    {
        var now = _timeProvider.GetUtcNow();
        Alarm? raised = null;
        lock (_stateLock)
        {
            if (_connectionLostAlarm is null)
            {
                raised = new Alarm(
                    Id: $"{Device.Id}:{ConnectionLostAlarmCode}",
                    DeviceId: Device.Id,
                    Code: ConnectionLostAlarmCode,
                    Severity: AlarmSeverity.Critical,
                    Message: $"PRTP connection lost: {reason}",
                    State: AlarmState.Active,
                    RaisedAt: now);
                _connectionLostAlarm = raised;
            }
        }

        if (raised is not null)
        {
            await _eventBus.PublishAsync(new AlarmRaisedEvent(Device.Id, raised, now), cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private async Task ClearConnectionLostAsync(CancellationToken cancellationToken)
    {
        var now = _timeProvider.GetUtcNow();
        Alarm? cleared = null;
        lock (_stateLock)
        {
            if (_connectionLostAlarm is not null)
            {
                cleared = _connectionLostAlarm.Clear(now);
                _connectionLostAlarm = null;
            }
        }

        if (cleared is not null)
        {
            await _eventBus.PublishAsync(new AlarmClearedEvent(Device.Id, cleared, now), cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
