using System.Globalization;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Core;
using Broadcast.Protocols.HyperDeck;

namespace Broadcast.Drivers.HyperDeck;

public sealed class HyperDeckDriver : IDeviceDriver, IMediaRecorderControl, ITelemetryProvider
{
    public const string ConnectionLostAlarmCode = "CONNECTION_LOST";
    public static readonly TimeSpan DefaultCommandTimeout = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan DefaultReconnectDelay = TimeSpan.FromMilliseconds(400);

    private readonly ITransport _transport;
    private readonly IEventBus _eventBus;
    private readonly HyperDeckCodec _codec;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _commandTimeout;
    private readonly TimeSpan _reconnectDelay;

    private readonly object _stateLock = new();
    private readonly SemaphoreSlim _commandLock = new(1, 1);
    private readonly Queue<TaskCompletionSource<HyperDeckMessage>> _pendingResponses = new();
    private readonly Dictionary<int, StorageSlotInfo> _slots = new();
    private readonly Dictionary<string, Parameter> _parameters = new(StringComparer.Ordinal);

    private Device _device;
    private ConnectionState _lastConnectionState;
    private Alarm? _connectionLostAlarm;
    private MediaTransportStatus _status = MediaTransportStatus.Unknown;
    private int _speed;
    private int? _activeSlotId = 1;
    private int? _activeClipId;
    private string _timecode = "00:00:00:00";
    private string? _videoFormat;
    private string? _modelName;
    private IReadOnlyList<MediaClipInfo> _clips = Array.Empty<MediaClipInfo>();
    private DateTimeOffset _updatedAt;

    private CancellationTokenSource? _loopCts;
    private Task? _readLoopTask;
    private int _disposed;

    public HyperDeckDriver(
        Device device,
        ITransport transport,
        IEventBus eventBus,
        HyperDeckCodec? codec = null,
        TimeProvider? timeProvider = null,
        TimeSpan? commandTimeout = null,
        TimeSpan? reconnectDelay = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(eventBus);

        _device = device;
        _transport = transport;
        _eventBus = eventBus;
        _codec = codec ?? new HyperDeckCodec();
        _timeProvider = timeProvider ?? TimeProvider.System;
        _commandTimeout = commandTimeout ?? DefaultCommandTimeout;
        _reconnectDelay = reconnectDelay ?? DefaultReconnectDelay;
        _lastConnectionState = transport.State;
        _updatedAt = _timeProvider.GetUtcNow();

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

        await SynchronizeStateAsync(cancellationToken).ConfigureAwait(false);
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

        FailAllPendingResponses(new InvalidOperationException("HyperDeck driver stopped."));
        await _transport.DisconnectAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<CommandResult> ExecuteCommandAsync(Command command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        try
        {
            switch (command.Action.Trim().ToLowerInvariant())
            {
                case "play":
                {
                    var speed = command.Arguments is not null && command.Arguments.TryGetValue("speed", out var s) &&
                                int.TryParse(s?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                        ? parsed
                        : 100;
                    await PlayAsync(speed, cancellationToken).ConfigureAwait(false);
                    return new CommandResult(command.Id, true, $"Playing at speed {speed}.", _timeProvider.GetUtcNow());
                }
                case "stop":
                    await StopAsync().ConfigureAwait(false);
                    return new CommandResult(command.Id, true, "Transport stopped.", _timeProvider.GetUtcNow());
                case "record":
                {
                    var name = command.Arguments is not null && command.Arguments.TryGetValue("clipName", out var n)
                        ? n?.ToString()
                        : null;
                    await RecordAsync(name, cancellationToken).ConfigureAwait(false);
                    return new CommandResult(command.Id, true, "Recording started.", _timeProvider.GetUtcNow());
                }
                case "slot":
                {
                    if (command.Arguments is null || !command.Arguments.TryGetValue("slotId", out var s) ||
                        !int.TryParse(s?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var slotId))
                    {
                        return new CommandResult(command.Id, false, "Argument 'slotId' is required.", _timeProvider.GetUtcNow());
                    }

                    await SelectSlotAsync(slotId, cancellationToken).ConfigureAwait(false);
                    return new CommandResult(command.Id, true, $"Selected slot {slotId}.", _timeProvider.GetUtcNow());
                }
                case "clip":
                {
                    if (command.Arguments is null || !command.Arguments.TryGetValue("clipId", out var c) ||
                        !int.TryParse(c?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var clipId))
                    {
                        return new CommandResult(command.Id, false, "Argument 'clipId' is required.", _timeProvider.GetUtcNow());
                    }

                    await SelectClipAsync(clipId, cancellationToken).ConfigureAwait(false);
                    return new CommandResult(command.Id, true, $"Selected clip {clipId}.", _timeProvider.GetUtcNow());
                }
                default:
                    return new CommandResult(command.Id, false, $"Unsupported HyperDeck action '{command.Action}'.", _timeProvider.GetUtcNow());
            }
        }
        catch (Exception ex)
        {
            return new CommandResult(command.Id, false, ex.Message, _timeProvider.GetUtcNow());
        }
    }

    public Task<MediaRecorderState> GetRecorderStateAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_stateLock)
        {
            return Task.FromResult(BuildStateUnlocked());
        }
    }

    public async Task PlayAsync(int speed = 100, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        await SendCommandAsync(HyperDeckCommand.Play(speed), cancellationToken).ConfigureAwait(false);
        await RefreshTransportAsync(cancellationToken).ConfigureAwait(false);
    }

    async Task IMediaRecorderControl.StopAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        await SendCommandAsync(HyperDeckCommand.Stop, cancellationToken).ConfigureAwait(false);
        await RefreshTransportAsync(cancellationToken).ConfigureAwait(false);
        await RefreshSlotsAndClipsAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task RecordAsync(string? clipName = null, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        await SendCommandAsync(HyperDeckCommand.Record(clipName), cancellationToken).ConfigureAwait(false);
        await RefreshTransportAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SelectSlotAsync(int slotId, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(slotId);

        await SendCommandAsync(HyperDeckCommand.SlotSelect(slotId), cancellationToken).ConfigureAwait(false);
        await RefreshTransportAsync(cancellationToken).ConfigureAwait(false);
        await RefreshSlotsAndClipsAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SelectClipAsync(int clipId, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(clipId);

        await SendCommandAsync(HyperDeckCommand.GotoClip(clipId), cancellationToken).ConfigureAwait(false);
        await RefreshTransportAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task<IReadOnlyList<Parameter>> PollParametersAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_stateLock)
        {
            IReadOnlyList<Parameter> snapshot = _parameters.Values
                .OrderBy(p => p.Id, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            return Task.FromResult(snapshot);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        _transport.StateChanged -= OnTransportStateChanged;
        await StopAsync(CancellationToken.None).ConfigureAwait(false);
        _commandLock.Dispose();
    }

    private async Task SynchronizeStateAsync(CancellationToken cancellationToken)
    {
        await TrySendNotifyAsync(HyperDeckCommand.Notify(transport: true), cancellationToken).ConfigureAwait(false);
        await TrySendNotifyAsync(HyperDeckCommand.Notify(slot: true), cancellationToken).ConfigureAwait(false);
        await RefreshTransportAsync(cancellationToken).ConfigureAwait(false);
        await RefreshSlotsAndClipsAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task TrySendNotifyAsync(HyperDeckCommand command, CancellationToken cancellationToken)
    {
        try
        {
            await SendCommandAsync(command, cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            // Continue initial sync if an older firmware rejects optional notify flags.
        }
    }

    private async Task RefreshTransportAsync(CancellationToken cancellationToken)
    {
        var response = await SendCommandAsync(HyperDeckCommand.TransportInfo, cancellationToken).ConfigureAwait(false);
        await ProcessMessageAsync(response, cancellationToken).ConfigureAwait(false);
    }

    private async Task RefreshSlotsAndClipsAsync(CancellationToken cancellationToken)
    {
        var slot1 = await SendCommandAsync(HyperDeckCommand.SlotInfo(1), cancellationToken).ConfigureAwait(false);
        await ProcessMessageAsync(slot1, cancellationToken).ConfigureAwait(false);

        try
        {
            var slot2 = await SendCommandAsync(HyperDeckCommand.SlotInfo(2), cancellationToken).ConfigureAwait(false);
            await ProcessMessageAsync(slot2, cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            // Single-slot HyperDeck models may return 109 out of range for slot 2.
        }

        try
        {
            var clips = await SendCommandAsync(HyperDeckCommand.ClipsGet, cancellationToken).ConfigureAwait(false);
            await ProcessMessageAsync(clips, cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            // No mounted media or empty clip list.
        }
    }

    private async Task<HyperDeckMessage> SendCommandAsync(HyperDeckCommand command, CancellationToken cancellationToken)
    {
        await _commandLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var tcs = new TaskCompletionSource<HyperDeckMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_stateLock)
            {
                _pendingResponses.Enqueue(tcs);
            }

            try
            {
                var payload = _codec.EncodeCommand(command);
                await _transport.SendAsync(payload, cancellationToken).ConfigureAwait(false);

                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutCts.CancelAfter(_commandTimeout);
                var response = await tcs.Task.WaitAsync(timeoutCts.Token).ConfigureAwait(false);

                if (response.IsError)
                {
                    throw new InvalidOperationException($"HyperDeck error {response.StatusCode}: {response.StatusText}");
                }

                return response;
            }
            catch
            {
                RemovePendingResponse(tcs);
                throw;
            }
        }
        finally
        {
            _commandLock.Release();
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
                    await HandleConnectionLossAndReconnectAsync(accumulated, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                var bytesRead = await _transport.ReceiveAsync(receiveBuffer, cancellationToken).ConfigureAwait(false);
                if (bytesRead <= 0)
                {
                    await HandleConnectionLossAndReconnectAsync(accumulated, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                for (var i = 0; i < bytesRead; i++)
                {
                    accumulated.Add(receiveBuffer[i]);
                }

                var mem = new ReadOnlyMemory<byte>(accumulated.ToArray());
                while (_codec.TryDecode(ref mem, out var message))
                {
                    if (message is not null)
                    {
                        await HandleIncomingMessageAsync(message, cancellationToken).ConfigureAwait(false);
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
            catch (Exception)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                await HandleConnectionLossAndReconnectAsync(accumulated, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task HandleConnectionLossAndReconnectAsync(List<byte> accumulated, CancellationToken cancellationToken)
    {
        accumulated.Clear();
        FailAllPendingResponses(new InvalidOperationException("HyperDeck connection lost."));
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
                // Ignore disconnect errors while recovering.
            }

            try
            {
                await Task.Delay(delay, _timeProvider, cancellationToken).ConfigureAwait(false);
                await _transport.ConnectAsync(cancellationToken).ConfigureAwait(false);
                await ClearConnectionLostAlarmIfNeededAsync(cancellationToken).ConfigureAwait(false);
                _ = Task.Run(() => TryResyncAfterReconnectAsync(cancellationToken), cancellationToken);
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

    private async Task TryResyncAfterReconnectAsync(CancellationToken cancellationToken)
    {
        try
        {
            await SynchronizeStateAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // Next reconnect cycle or command will retry.
        }
    }

    private async Task HandleIncomingMessageAsync(HyperDeckMessage message, CancellationToken cancellationToken)
    {
        if (message.IsAsyncNotification)
        {
            await ProcessMessageAsync(message, cancellationToken).ConfigureAwait(false);
            return;
        }

        TaskCompletionSource<HyperDeckMessage>? waiter = null;
        lock (_stateLock)
        {
            if (_pendingResponses.Count > 0)
            {
                waiter = _pendingResponses.Dequeue();
            }
        }

        if (waiter is not null)
        {
            waiter.TrySetResult(message);
        }
        else
        {
            await ProcessMessageAsync(message, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task ProcessMessageAsync(HyperDeckMessage message, CancellationToken cancellationToken)
    {
        var now = _timeProvider.GetUtcNow();
        MediaRecorderState? stateToPublish = null;
        List<ParameterChangedEvent>? paramEvents = null;

        lock (_stateLock)
        {
            var changed = false;

            if (message.TryToConnectionInfo(out var modelName, out _))
            {
                if (!string.IsNullOrWhiteSpace(modelName) && !string.Equals(_modelName, modelName, StringComparison.Ordinal))
                {
                    _modelName = modelName;
                    changed = true;
                }
            }
            else if (message.TryToTransportUpdate(out var transport) && transport is not null)
            {
                _status = transport.Status;
                _speed = transport.Speed;
                _activeSlotId = transport.SlotId;
                _activeClipId = transport.ClipId;
                _timecode = transport.Timecode;
                if (!string.IsNullOrWhiteSpace(transport.VideoFormat))
                {
                    _videoFormat = transport.VideoFormat;
                }

                changed = true;
            }
            else if (message.TryToSlotInfo(out var slot) && slot is not null)
            {
                _slots[slot.SlotId] = slot;
                changed = true;
            }
            else if (message.TryToClips(out var clips))
            {
                _clips = clips;
                changed = true;
            }

            if (changed)
            {
                _updatedAt = now;
                stateToPublish = BuildStateUnlocked();
                paramEvents = UpdateParametersUnlocked(now);
            }
        }

        if (stateToPublish is not null)
        {
            await _eventBus.PublishAsync(
                    new MediaRecorderStateChangedEvent(_device.Id, stateToPublish, now),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        if (paramEvents is not null)
        {
            foreach (var pe in paramEvents)
            {
                await _eventBus.PublishAsync(pe, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private List<ParameterChangedEvent> UpdateParametersUnlocked(DateTimeOffset now)
    {
        var events = new List<ParameterChangedEvent>(7);

        void SetParam(string id, string name, object? value, string? unit = null, int? portIndex = null, RouterPortDirection? portDirection = null, string? category = null)
        {
            var previous = _parameters.GetValueOrDefault(id);
            var next = new Parameter(_device.Id, id, name, value, now, unit, IsValid: true, PortIndex: portIndex, PortDirection: portDirection, Category: category);
            if (previous is null || !Equals(previous.Value, value))
            {
                _parameters[id] = next;
                events.Add(new ParameterChangedEvent(_device.Id, next, now, previous));
            }
            else
            {
                _parameters[id] = next;
            }
        }

        SetParam("recorder.status", "Transport Status", _status.ToString(), portIndex: 0, portDirection: RouterPortDirection.Output, category: "Transport");
        SetParam("recorder.timecode", "Timecode", _timecode, portIndex: 0, portDirection: RouterPortDirection.Output, category: "Transport");
        SetParam("recorder.active_slot", "Active Slot", _activeSlotId, category: "Hardware");
        SetParam("recorder.active_clip", "Active Clip", _activeClipId, category: "Transport");
        SetParam("recorder.video_format", "Video Format", _videoFormat ?? "Unknown", portIndex: 0, portDirection: RouterPortDirection.Output, category: "Signal");

        if (_slots.TryGetValue(1, out var s1))
        {
            SetParam("recorder.slot1.remaining_sec", "Slot 1 Remaining", s1.RecordingTimeSeconds, "s");
        }

        if (_slots.TryGetValue(2, out var s2))
        {
            SetParam("recorder.slot2.remaining_sec", "Slot 2 Remaining", s2.RecordingTimeSeconds, "s");
        }

        return events;
    }

    private MediaRecorderState BuildStateUnlocked() =>
        new(
            DeviceId: _device.Id,
            Status: _status,
            Speed: _speed,
            ActiveSlotId: _activeSlotId,
            ActiveClipId: _activeClipId,
            Timecode: _timecode,
            VideoFormat: _videoFormat,
            ModelName: _modelName,
            Slots: _slots.Values.OrderBy(s => s.SlotId).ToArray(),
            Clips: _clips,
            UpdatedAt: _updatedAt);

    private void RemovePendingResponse(TaskCompletionSource<HyperDeckMessage> target)
    {
        lock (_stateLock)
        {
            if (_pendingResponses.Count == 0)
            {
                return;
            }

            var kept = new List<TaskCompletionSource<HyperDeckMessage>>(_pendingResponses.Count);
            while (_pendingResponses.Count > 0)
            {
                var item = _pendingResponses.Dequeue();
                if (!ReferenceEquals(item, target))
                {
                    kept.Add(item);
                }
            }

            foreach (var item in kept)
            {
                _pendingResponses.Enqueue(item);
            }
        }
    }

    private void FailAllPendingResponses(Exception exception)
    {
        List<TaskCompletionSource<HyperDeckMessage>> waiters;
        lock (_stateLock)
        {
            waiters = [.. _pendingResponses];
            _pendingResponses.Clear();
        }

        foreach (var waiter in waiters)
        {
            waiter.TrySetException(exception);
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
                    message: $"Connection lost to HyperDeck '{_device.Name}' ({_device.Endpoint}).",
                    raisedAt: now);
                raised = _connectionLostAlarm;
            }
        }

        if (raised is not null)
        {
            await _eventBus.PublishAsync(new AlarmRaisedEvent(_device.Id, raised, now), cancellationToken)
                .ConfigureAwait(false);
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
            await _eventBus.PublishAsync(new AlarmClearedEvent(_device.Id, cleared, now), cancellationToken)
                .ConfigureAwait(false);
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
