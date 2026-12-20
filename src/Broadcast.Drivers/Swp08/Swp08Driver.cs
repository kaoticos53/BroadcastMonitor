using System.Globalization;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Core;
using Broadcast.Protocols.Swp08;

namespace Broadcast.Drivers.Swp08;

public sealed class Swp08Driver : IDeviceDriver, IRouterControl
{
    public const string ConnectionLostAlarmCode = "CONNECTION_LOST";
    public static readonly TimeSpan DefaultAckTimeout = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan DefaultReconnectDelay = TimeSpan.FromMilliseconds(500);

    private readonly ITransport _transport;
    private readonly IEventBus _eventBus;
    private readonly Swp08Codec _codec;
    private readonly TimeProvider _timeProvider;
    private readonly byte _matrix;
    private readonly byte _defaultLevel;
    private readonly TimeSpan _ackTimeout;
    private readonly TimeSpan _reconnectDelay;

    private readonly object _stateLock = new();
    private readonly Dictionary<PortKey, RouterPort> _ports = new();
    private readonly Dictionary<CrosspointKey, Crosspoint> _crosspoints = new();
    private readonly Queue<TaskCompletionSource> _pendingAcks = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    private Device _device;
    private ConnectionState _lastConnectionState;
    private Alarm? _connectionLostAlarm;
    private CancellationTokenSource? _loopCts;
    private Task? _readLoopTask;
    private int _disposed;

    public Swp08Driver(
        Device device,
        ITransport transport,
        IEventBus eventBus,
        Swp08Codec? codec = null,
        TimeProvider? timeProvider = null,
        byte matrix = 0,
        byte defaultLevel = 0,
        int inputCount = 16,
        int outputCount = 16,
        TimeSpan? ackTimeout = null,
        TimeSpan? reconnectDelay = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(eventBus);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(inputCount);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(outputCount);

        _device = device;
        _transport = transport;
        _eventBus = eventBus;
        _codec = codec ?? new Swp08Codec();
        _timeProvider = timeProvider ?? TimeProvider.System;
        _matrix = matrix;
        _defaultLevel = defaultLevel;
        _ackTimeout = ackTimeout ?? DefaultAckTimeout;
        _reconnectDelay = reconnectDelay ?? DefaultReconnectDelay;
        _lastConnectionState = transport.State;

        var defaultLevelName = FormatLevelName(defaultLevel);
        for (var i = 0; i < inputCount; i++)
        {
            _ports[new PortKey(RouterPortDirection.Input, defaultLevelName, i)] =
                new RouterPort(i, $"Input {i + 1}", RouterPortDirection.Input, defaultLevelName, IsLocked: false);
        }

        for (var i = 0; i < outputCount; i++)
        {
            _ports[new PortKey(RouterPortDirection.Output, defaultLevelName, i)] =
                new RouterPort(i, $"Output {i + 1}", RouterPortDirection.Output, defaultLevelName, IsLocked: false);
        }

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
            if (_readLoopTask is not null && !_readLoopTask.IsCompleted)
            {
                return;
            }

            _loopCts = new CancellationTokenSource();
            _readLoopTask = RunReadLoopAsync(_loopCts.Token);
        }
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
                    // Expected on stop.
                }
            }

            loopCts.Dispose();
        }

        FailAllPendingAcks(new InvalidOperationException("SW-P-08 driver stopped."));
        await _transport.DisconnectAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task<IReadOnlyList<RouterPort>> GetPortsAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_stateLock)
        {
            IReadOnlyList<RouterPort> snapshot = _ports.Values
                .OrderBy(p => p.Direction)
                .ThenBy(p => p.Level, StringComparer.OrdinalIgnoreCase)
                .ThenBy(p => p.Index)
                .ToArray();
            return Task.FromResult(snapshot);
        }
    }

    public Task<IReadOnlyList<Crosspoint>> GetCrosspointsAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_stateLock)
        {
            IReadOnlyList<Crosspoint> snapshot = _crosspoints.Values
                .OrderBy(c => c.Level, StringComparer.OrdinalIgnoreCase)
                .ThenBy(c => c.DestinationIndex)
                .ToArray();
            return Task.FromResult(snapshot);
        }
    }

    public async Task<Crosspoint> RouteAsync(
        int destinationIndex,
        int sourceIndex,
        string level = "Video",
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);

        var levelByte = ParseLevelIndex(level, _defaultLevel);
        var levelName = FormatLevelName(levelByte);
        var message = new Swp08CrosspointConnectMessage(_matrix, levelByte, destinationIndex, sourceIndex);

        await SendCommandAndWaitAckAsync(message, cancellationToken).ConfigureAwait(false);

        var key = new CrosspointKey(levelName, destinationIndex);
        lock (_stateLock)
        {
            if (_crosspoints.TryGetValue(key, out var confirmed))
            {
                return confirmed;
            }

            return new Crosspoint(
                DeviceId: _device.Id,
                DestinationIndex: destinationIndex,
                SourceIndex: sourceIndex,
                Level: levelName,
                IsLocked: false,
                UpdatedAt: _timeProvider.GetUtcNow());
        }
    }

    public Task<Crosspoint> TakeAsync(
        int destinationIndex,
        int sourceIndex,
        string level = "Video",
        CancellationToken cancellationToken = default) =>
        RouteAsync(destinationIndex, sourceIndex, level, cancellationToken);

    public async Task<CommandResult> ExecuteCommandAsync(
        Command command,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        ArgumentNullException.ThrowIfNull(command);

        var action = command.Action.Trim().ToLowerInvariant();
        try
        {
            if (action is "route" or "take")
            {
                var destination = GetRequiredIntArg(command, "destination");
                var source = GetRequiredIntArg(command, "source");
                var level = GetOptionalStringArg(command, "level") ?? FormatLevelName(_defaultLevel);
                var xpt = await RouteAsync(destination, source, level, cancellationToken).ConfigureAwait(false);
                return new CommandResult(
                    command.Id,
                    true,
                    $"SW-P-08 routed {xpt.Level} destination {xpt.DestinationIndex} to source {xpt.SourceIndex}.",
                    _timeProvider.GetUtcNow());
            }

            return new CommandResult(
                command.Id,
                false,
                $"Unsupported command action '{command.Action}'.",
                _timeProvider.GetUtcNow());
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new CommandResult(command.Id, false, ex.Message, _timeProvider.GetUtcNow());
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _transport.StateChanged -= OnTransportStateChanged;
        await StopAsync(CancellationToken.None).ConfigureAwait(false);
        _sendLock.Dispose();
    }

    private async Task SendCommandAndWaitAckAsync(Swp08Message message, CancellationToken cancellationToken)
    {
        var payload = _codec.Encode(message);
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await _sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            lock (_stateLock)
            {
                _pendingAcks.Enqueue(tcs);
            }

            try
            {
                await _transport.SendAsync(payload, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                RemovePendingAck(tcs);
                throw;
            }
        }
        finally
        {
            _sendLock.Release();
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(_ackTimeout);

        try
        {
            await tcs.Task.WaitAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested && timeoutCts.IsCancellationRequested)
        {
            var timeoutEx = new TimeoutException($"Timed out waiting for SW-P-08 ACK after {_ackTimeout}.", ex);
            FailAllPendingAcks(timeoutEx);
            throw timeoutEx;
        }
        catch
        {
            RemovePendingAck(tcs);
            throw;
        }
    }

    private async Task RunReadLoopAsync(CancellationToken cancellationToken)
    {
        var receiveBuffer = new byte[4096];

        while (!cancellationToken.IsCancellationRequested)
        {
            int read;
            try
            {
                read = await _transport.ReceiveAsync(receiveBuffer, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (TimeoutException)
            {
                continue;
            }
            catch (Exception ex) when (ex is IOException or System.Net.Sockets.SocketException or InvalidOperationException)
            {
                FailAllPendingAcks(ex);
                _codec.ResetBuffer();
                await HandleConnectionDropAndReconnectAsync(ex.Message, cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (read == 0)
            {
                var closeEx = new IOException("SW-P-08 connection closed by remote host.");
                FailAllPendingAcks(closeEx);
                _codec.ResetBuffer();
                await HandleConnectionDropAndReconnectAsync(closeEx.Message, cancellationToken).ConfigureAwait(false);
                continue;
            }

            IReadOnlyList<Swp08Message> messages;
            try
            {
                messages = _codec.Feed(receiveBuffer.AsSpan(0, read));
            }
            catch (InvalidDataException)
            {
                await SendNakSafeAsync(cancellationToken).ConfigureAwait(false);
                continue;
            }

            foreach (var message in messages)
            {
                await HandleMessageAsync(message, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task HandleMessageAsync(Swp08Message message, CancellationToken cancellationToken)
    {
        switch (message)
        {
            case Swp08AckMessage:
                SettleNextPendingAck(null);
                break;

            case Swp08NakMessage:
                SettleNextPendingAck(new InvalidOperationException("SW-P-08 router rejected command with NAK."));
                break;

            case Swp08CrosspointTallyMessage tally:
                await ApplyCrosspointUpdateAsync(tally.Level, tally.Destination, tally.Source, cancellationToken)
                    .ConfigureAwait(false);
                break;

            case Swp08CrosspointConnectMessage connect:
                await ApplyCrosspointUpdateAsync(connect.Level, connect.Destination, connect.Source, cancellationToken)
                    .ConfigureAwait(false);
                break;
        }
    }

    private async Task ApplyCrosspointUpdateAsync(
        byte levelByte,
        int destination,
        int source,
        CancellationToken cancellationToken)
    {
        var levelName = FormatLevelName(levelByte);
        var key = new CrosspointKey(levelName, destination);
        var now = _timeProvider.GetUtcNow();
        CrosspointChangedEvent? evt = null;

        lock (_stateLock)
        {
            _crosspoints.TryGetValue(key, out var previous);
            var updated = new Crosspoint(_device.Id, destination, source, levelName, previous?.IsLocked ?? false, now);
            _crosspoints[key] = updated;

            if (previous is null || previous.SourceIndex != updated.SourceIndex)
            {
                evt = new CrosspointChangedEvent(_device.Id, updated, now, previous);
            }
        }

        if (evt is not null)
        {
            await _eventBus.PublishAsync(evt, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task HandleConnectionDropAndReconnectAsync(string reason, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        await RaiseConnectionLostAlarmAsync(reason, cancellationToken).ConfigureAwait(false);

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await _transport.DisconnectAsync(cancellationToken).ConfigureAwait(false);
                await Task.Delay(_reconnectDelay, _timeProvider, cancellationToken).ConfigureAwait(false);
                await _transport.ConnectAsync(cancellationToken).ConfigureAwait(false);
                await ClearConnectionLostAlarmAsync(cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch
            {
                try
                {
                    await Task.Delay(_reconnectDelay, _timeProvider, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return;
                }
            }
        }
    }

    private async Task RaiseConnectionLostAlarmAsync(string reason, CancellationToken cancellationToken)
    {
        Alarm alarm;
        string deviceId;
        var now = _timeProvider.GetUtcNow();

        lock (_stateLock)
        {
            if (_connectionLostAlarm is not null)
            {
                return;
            }

            deviceId = _device.Id;
            alarm = Alarm.Raise(
                id: $"{deviceId}:connection_lost",
                deviceId: deviceId,
                code: ConnectionLostAlarmCode,
                severity: AlarmSeverity.Critical,
                message: $"SW-P-08 TCP connection lost: {reason}",
                raisedAt: now);
            _connectionLostAlarm = alarm;
        }

        try
        {
            await _eventBus.PublishAsync(new AlarmRaisedEvent(deviceId, alarm, now), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private async Task ClearConnectionLostAlarmAsync(CancellationToken cancellationToken)
    {
        Alarm? cleared = null;
        string deviceId;
        var now = _timeProvider.GetUtcNow();

        lock (_stateLock)
        {
            deviceId = _device.Id;
            if (_connectionLostAlarm is not null)
            {
                cleared = _connectionLostAlarm.Clear(now);
                _connectionLostAlarm = null;
            }
        }

        if (cleared is null)
        {
            return;
        }

        try
        {
            await _eventBus.PublishAsync(new AlarmClearedEvent(deviceId, cleared, now), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private async Task SendNakSafeAsync(CancellationToken cancellationToken)
    {
        try
        {
            var nak = _codec.Encode(new Swp08NakMessage());
            await _transport.SendAsync(nak, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // Ignore send failure while already handling corrupt frame.
        }
    }

    private void SettleNextPendingAck(Exception? error)
    {
        TaskCompletionSource? tcs = null;
        lock (_stateLock)
        {
            if (_pendingAcks.Count > 0)
            {
                tcs = _pendingAcks.Dequeue();
            }
        }

        if (tcs is null)
        {
            return;
        }

        if (error is null)
        {
            tcs.TrySetResult();
        }
        else
        {
            tcs.TrySetException(error);
        }
    }

    private void RemovePendingAck(TaskCompletionSource target)
    {
        lock (_stateLock)
        {
            if (_pendingAcks.Count == 0)
            {
                return;
            }

            var remaining = new Queue<TaskCompletionSource>(_pendingAcks.Count);
            while (_pendingAcks.Count > 0)
            {
                var current = _pendingAcks.Dequeue();
                if (!ReferenceEquals(current, target))
                {
                    remaining.Enqueue(current);
                }
            }

            while (remaining.Count > 0)
            {
                _pendingAcks.Enqueue(remaining.Dequeue());
            }
        }
    }

    private void FailAllPendingAcks(Exception exception)
    {
        List<TaskCompletionSource> pending;
        lock (_stateLock)
        {
            pending = new List<TaskCompletionSource>(_pendingAcks);
            _pendingAcks.Clear();
        }

        foreach (var tcs in pending)
        {
            tcs.TrySetException(exception);
        }
    }

    private void OnTransportStateChanged(object? sender, ConnectionState newState)
    {
        ConnectionState previous;
        string deviceId;
        var now = _timeProvider.GetUtcNow();

        lock (_stateLock)
        {
            previous = _lastConnectionState;
            _lastConnectionState = newState;
            _device = _device with { ConnectionState = newState };
            deviceId = _device.Id;
        }

        if (previous == newState)
        {
            return;
        }

        if (newState is ConnectionState.Disconnected or ConnectionState.Faulted)
        {
            FailAllPendingAcks(new IOException($"SW-P-08 transport transitioned to {newState}."));
        }

        var evt = new ConnectionStateChangedEvent(deviceId, previous, newState, now);
        _ = PublishStateEventSafeAsync(evt);
    }

    private async Task PublishStateEventSafeAsync(ConnectionStateChangedEvent evt)
    {
        try
        {
            await _eventBus.PublishAsync(evt, CancellationToken.None).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private static string FormatLevelName(byte level) => level switch
    {
        0 => "Video",
        1 => "Audio",
        _ => $"Level {level}"
    };

    private static byte ParseLevelIndex(string level, byte defaultLevel)
    {
        if (string.IsNullOrWhiteSpace(level))
        {
            return defaultLevel;
        }

        if (string.Equals(level, "Video", StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        if (string.Equals(level, "Audio", StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }

        if (level.StartsWith("Level ", StringComparison.OrdinalIgnoreCase) &&
            byte.TryParse(level[6..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedPrefix) &&
            parsedPrefix <= 15)
        {
            return parsedPrefix;
        }

        if (byte.TryParse(level, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) &&
            parsed <= 15)
        {
            return parsed;
        }

        throw new ArgumentOutOfRangeException(nameof(level), level, "SW-P-08 level must be 'Video', 'Audio', 'Level 0..15', or '0..15'.");
    }

    private static int GetRequiredIntArg(Command command, string name)
    {
        if (command.Arguments is null || !command.Arguments.TryGetValue(name, out var raw) || raw is null)
        {
            throw new ArgumentException($"Command '{command.Action}' requires integer argument '{name}'.");
        }

        return Convert.ToInt32(raw, CultureInfo.InvariantCulture);
    }

    private static string? GetOptionalStringArg(Command command, string name)
    {
        if (command.Arguments is null || !command.Arguments.TryGetValue(name, out var raw) || raw is null)
        {
            return null;
        }

        return Convert.ToString(raw, CultureInfo.InvariantCulture);
    }

    private readonly record struct PortKey(RouterPortDirection Direction, string Level, int Index);
    private readonly record struct CrosspointKey(string Level, int DestinationIndex);
}
