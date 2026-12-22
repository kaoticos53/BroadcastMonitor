using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Core;
using Broadcast.Protocols.EmberPlus;

namespace Broadcast.Drivers.EmberPlus;

public sealed class EmberPlusDriver : IDeviceDriver, ITelemetryProvider
{
    public const string ConnectionLostAlarmCode = "CONNECTION_LOST";
    public static readonly TimeSpan DefaultReconnectDelay = TimeSpan.FromMilliseconds(500);

    private readonly ITransport _transport;
    private readonly IEventBus _eventBus;
    private readonly S101Codec _s101Codec;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _reconnectDelay;

    private readonly object _stateLock = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly Dictionary<string, Parameter> _parameters = new(StringComparer.Ordinal);
    private readonly List<byte> _multiPacketBuffer = new();

    private Device _device;
    private ConnectionState _lastConnectionState;
    private Alarm? _connectionLostAlarm;
    private CancellationTokenSource? _loopCts;
    private Task? _readLoopTask;
    private int _disposed;

    public EmberPlusDriver(
        Device device,
        ITransport transport,
        IEventBus eventBus,
        S101Codec? s101Codec = null,
        TimeProvider? timeProvider = null,
        TimeSpan? reconnectDelay = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(eventBus);

        _device = device;
        _transport = transport;
        _eventBus = eventBus;
        _s101Codec = s101Codec ?? new S101Codec();
        _timeProvider = timeProvider ?? TimeProvider.System;
        _reconnectDelay = reconnectDelay ?? DefaultReconnectDelay;
        _lastConnectionState = transport.State;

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

        lock (_stateLock)
        {
            if (_readLoopTask is null || _readLoopTask.IsCompleted)
            {
                _loopCts = new CancellationTokenSource();
                _readLoopTask = RunReadLoopAsync(_loopCts.Token);
            }
        }

        await RequestDirectoryAsync(null, cancellationToken).ConfigureAwait(false);
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        CancellationTokenSource? loopCts;
        Task? readLoopTask;

        lock (_stateLock)
        {
            loopCts = _loopCts;
            readLoopTask = _readLoopTask;
            _loopCts = null;
            _readLoopTask = null;
        }

        if (loopCts is not null)
        {
            await loopCts.CancelAsync().ConfigureAwait(false);
            if (readLoopTask is not null)
            {
                try
                {
                    await readLoopTask.WaitAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // Expected on shutdown.
                }
            }

            loopCts.Dispose();
        }

        await _transport.DisconnectAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<Parameter>> PollParametersAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);

        bool isEmpty;
        lock (_stateLock)
        {
            isEmpty = _parameters.Count == 0;
        }

        if (isEmpty && _transport.State == ConnectionState.Connected)
        {
            await RequestDirectoryAsync(null, cancellationToken).ConfigureAwait(false);
        }

        lock (_stateLock)
        {
            IReadOnlyList<Parameter> snapshot = _parameters.Values
                .OrderBy(p => p.Id, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            return snapshot;
        }
    }

    public async Task<CommandResult> ExecuteCommandAsync(Command command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (string.Equals(command.Action, "get_directory", StringComparison.OrdinalIgnoreCase))
        {
            await RequestDirectoryAsync(null, cancellationToken).ConfigureAwait(false);
            return new CommandResult(command.Id, true, "Requested Ember+ root directory.", _timeProvider.GetUtcNow());
        }

        return new CommandResult(command.Id, false, $"Unsupported Ember+ action '{command.Action}'.", _timeProvider.GetUtcNow());
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        _transport.StateChanged -= OnTransportStateChanged;
        await StopAsync(CancellationToken.None).ConfigureAwait(false);
        _sendLock.Dispose();
    }

    private async Task RequestDirectoryAsync(int[]? path, CancellationToken cancellationToken)
    {
        var glow = GlowCodec.EncodeGetDirectory(path);
        var frame = S101Frame.CreateEmberData(glow);
        await SendFrameAsync(frame, cancellationToken).ConfigureAwait(false);
    }

    private async Task SendFrameAsync(S101Frame frame, CancellationToken cancellationToken)
    {
        await _sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var encoded = _s101Codec.Encode(frame);
            await _transport.SendAsync(encoded, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private async Task RunReadLoopAsync(CancellationToken cancellationToken)
    {
        var receiveBuffer = new byte[4096];
        var accumulated = new List<byte>(4096);

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                if (_transport.State != ConnectionState.Connected)
                {
                    await HandleDisconnectAndReconnectAsync(accumulated, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                var bytesRead = await _transport.ReceiveAsync(receiveBuffer, cancellationToken).ConfigureAwait(false);
                if (bytesRead <= 0)
                {
                    await HandleDisconnectAndReconnectAsync(accumulated, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                for (var i = 0; i < bytesRead; i++)
                {
                    accumulated.Add(receiveBuffer[i]);
                }

                var mem = new ReadOnlyMemory<byte>(accumulated.ToArray());
                while (_s101Codec.TryDecode(ref mem, out var frame))
                {
                    if (frame is not null)
                    {
                        await HandleFrameAsync(frame, cancellationToken).ConfigureAwait(false);
                    }
                }

                var remaining = mem.ToArray();
                accumulated.Clear();
                accumulated.AddRange(remaining);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                await HandleDisconnectAndReconnectAsync(accumulated, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task HandleFrameAsync(S101Frame frame, CancellationToken cancellationToken)
    {
        if (frame.Command == S101Command.KeepAliveRequest)
        {
            await SendFrameAsync(S101Frame.CreateKeepAliveResponse(), cancellationToken).ConfigureAwait(false);
            return;
        }

        if (frame.Command != S101Command.EmberPacket)
        {
            return;
        }

        byte[] completePayload;
        lock (_stateLock)
        {
            if ((frame.Flags & S101Constants.FlagFirstPacket) != 0)
            {
                _multiPacketBuffer.Clear();
            }

            _multiPacketBuffer.AddRange(frame.Payload.ToArray());

            if ((frame.Flags & S101Constants.FlagLastPacket) == 0)
            {
                return;
            }

            completePayload = _multiPacketBuffer.ToArray();
            _multiPacketBuffer.Clear();
        }

        var packet = GlowCodec.DecodeTreePacket(completePayload);
        if (packet.Parameters.Count == 0)
        {
            return;
        }

        var now = _timeProvider.GetUtcNow();
        var events = new List<ParameterChangedEvent>(packet.Parameters.Count);
        lock (_stateLock)
        {
            foreach (var p in packet.Parameters)
            {
                var paramId = p.Path.Length > 0 ? string.Join(".", p.Path) : p.Identifier;
                var name = string.IsNullOrWhiteSpace(p.Description) ? p.Identifier : p.Description!;
                var previous = _parameters.GetValueOrDefault(paramId);
                var next = new Parameter(_device.Id, paramId, name, p.Value, now, null, IsValid: true);
                _parameters[paramId] = next;
                if (previous is null || !Equals(previous.Value, next.Value))
                {
                    events.Add(new ParameterChangedEvent(_device.Id, next, now, previous));
                }
            }
        }

        foreach (var evt in events)
        {
            await _eventBus.PublishAsync(evt, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task HandleDisconnectAndReconnectAsync(List<byte> accumulated, CancellationToken cancellationToken)
    {
        accumulated.Clear();
        lock (_stateLock)
        {
            _multiPacketBuffer.Clear();
        }

        await RaiseConnectionLostAlarmIfNeededAsync(cancellationToken).ConfigureAwait(false);
        var delay = _reconnectDelay;

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await _transport.DisconnectAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                // Ignore cleanup error during reconnect.
            }

            try
            {
                await Task.Delay(delay, _timeProvider, cancellationToken).ConfigureAwait(false);
                await _transport.ConnectAsync(cancellationToken).ConfigureAwait(false);
                await ClearConnectionLostAlarmIfNeededAsync(cancellationToken).ConfigureAwait(false);
                await RequestDirectoryAsync(null, cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch
            {
                delay = TimeSpan.FromMilliseconds(Math.Min(delay.TotalMilliseconds * 2, 5000));
            }
        }
    }

    private async Task RaiseConnectionLostAlarmIfNeededAsync(CancellationToken cancellationToken)
    {
        Alarm? raised = null;
        var now = _timeProvider.GetUtcNow();
        lock (_stateLock)
        {
            if (_connectionLostAlarm is null || _connectionLostAlarm.State == AlarmState.Cleared)
            {
                _connectionLostAlarm = Alarm.Raise(
                    id: $"{_device.Id}:{ConnectionLostAlarmCode}:{now.ToUnixTimeMilliseconds()}",
                    deviceId: _device.Id,
                    code: ConnectionLostAlarmCode,
                    severity: AlarmSeverity.Critical,
                    message: $"Connection lost to Ember+ device '{_device.Name}' ({_device.Endpoint}).",
                    raisedAt: now);
                raised = _connectionLostAlarm;
            }
        }

        if (raised is not null)
        {
            await _eventBus.PublishAsync(new AlarmRaisedEvent(_device.Id, raised, now), cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task ClearConnectionLostAlarmIfNeededAsync(CancellationToken cancellationToken)
    {
        Alarm? cleared = null;
        var now = _timeProvider.GetUtcNow();
        lock (_stateLock)
        {
            if (_connectionLostAlarm is not null && _connectionLostAlarm.State != AlarmState.Cleared)
            {
                cleared = _connectionLostAlarm.Clear(now);
                _connectionLostAlarm = cleared;
            }
        }

        if (cleared is not null)
        {
            await _eventBus.PublishAsync(new AlarmClearedEvent(_device.Id, cleared, now), cancellationToken).ConfigureAwait(false);
        }
    }

    private void OnTransportStateChanged(object? sender, ConnectionState newState)
    {
        ConnectionState previous;
        Device updated;
        var now = _timeProvider.GetUtcNow();
        lock (_stateLock)
        {
            previous = _lastConnectionState;
            if (previous == newState)
            {
                return;
            }

            _lastConnectionState = newState;
            _device = _device with { ConnectionState = newState };
            updated = _device;
        }

        _ = _eventBus.PublishAsync(
            new ConnectionStateChangedEvent(updated.Id, previous, newState, now),
            CancellationToken.None);
    }
}
