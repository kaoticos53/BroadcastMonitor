using System.Globalization;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Core;
using Broadcast.Protocols.Videohub;

namespace Broadcast.Drivers.Videohub;

public sealed class VideohubDriver : IDeviceDriver, IRouterControl
{
    private const string VideoLevel = "Video";
    private const string MonitoringLevel = "Monitoring";
    private const string SerialLevel = "Serial";

    private readonly ITransport _transport;
    private readonly IEventBus _eventBus;
    private readonly IProtocolCodec<VideohubMessage> _codec;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _ackTimeout;

    private readonly object _stateLock = new();
    private readonly Dictionary<PortKey, RouterPort> _ports = new();
    private readonly Dictionary<CrosspointKey, Crosspoint> _crosspoints = new();
    private readonly Queue<TaskCompletionSource> _pendingAcks = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    private Device _device;
    private ConnectionState _lastConnectionState;
    private CancellationTokenSource? _loopCts;
    private Task? _readLoopTask;
    private int _disposed;

    public VideohubDriver(
        Device device,
        ITransport transport,
        IEventBus eventBus,
        IProtocolCodec<VideohubMessage>? codec = null,
        TimeProvider? timeProvider = null,
        TimeSpan? ackTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(eventBus);

        _device = device;
        _transport = transport;
        _eventBus = eventBus;
        _codec = codec ?? new VideohubCodec();
        _timeProvider = timeProvider ?? TimeProvider.System;
        _ackTimeout = ackTimeout ?? TimeSpan.FromSeconds(2);
        _lastConnectionState = transport.State;

        if (_ackTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(ackTimeout), "ackTimeout must be greater than zero.");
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

        FailAllPendingAcks(new InvalidOperationException("Videohub driver stopped."));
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
        string level = VideoLevel,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        ArgumentOutOfRangeException.ThrowIfNegative(destinationIndex);
        ArgumentOutOfRangeException.ThrowIfNegative(sourceIndex);

        var normalizedLevel = NormalizeLevel(level);
        var section = MapRoutingSection(normalizedLevel);
        var key = new CrosspointKey(normalizedLevel, destinationIndex);

        lock (_stateLock)
        {
            if (_crosspoints.TryGetValue(key, out var current) && current.IsLocked)
            {
                throw new InvalidOperationException(
                    $"Destination {destinationIndex} on level '{normalizedLevel}' is locked.");
            }
        }

        var message = new VideohubRoutingMessage(
            section,
            new Dictionary<int, int> { [destinationIndex] = sourceIndex });

        await SendCommandAndWaitAckAsync(message, cancellationToken).ConfigureAwait(false);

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
                Level: normalizedLevel,
                IsLocked: false,
                UpdatedAt: _timeProvider.GetUtcNow());
        }
    }

    public async Task<CommandResult> ExecuteCommandAsync(
        Command command,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        ArgumentNullException.ThrowIfNull(command);

        var action = command.Action.Trim().ToLowerInvariant();
        try
        {
            switch (action)
            {
                case "ping":
                    await SendCommandAndWaitAckAsync(new VideohubPingMessage(), cancellationToken).ConfigureAwait(false);
                    return new CommandResult(command.Id, true, "PING acknowledged.", _timeProvider.GetUtcNow());

                case "route":
                {
                    var destination = GetRequiredIntArg(command, "destination");
                    var source = GetRequiredIntArg(command, "source");
                    var level = GetOptionalStringArg(command, "level") ?? VideoLevel;
                    var crosspoint = await RouteAsync(destination, source, level, cancellationToken).ConfigureAwait(false);
                    return new CommandResult(
                        command.Id,
                        true,
                        $"Routed {crosspoint.Level} destination {crosspoint.DestinationIndex} to source {crosspoint.SourceIndex}.",
                        _timeProvider.GetUtcNow());
                }

                case "lock":
                case "unlock":
                case "force_unlock":
                {
                    var index = GetRequiredIntArg(command, "destination");
                    var level = NormalizeLevel(GetOptionalStringArg(command, "level") ?? VideoLevel);
                    var lockState = action switch
                    {
                        "lock" => VideohubLockState.Owned,
                        "unlock" => VideohubLockState.Unlocked,
                        _ => VideohubLockState.ForceUnlock
                    };

                    var lockMessage = new VideohubLocksMessage(
                        MapLockSection(level),
                        new Dictionary<int, VideohubLockState> { [index] = lockState });

                    await SendCommandAndWaitAckAsync(lockMessage, cancellationToken).ConfigureAwait(false);
                    return new CommandResult(command.Id, true, $"Lock state '{lockState}' acknowledged.", _timeProvider.GetUtcNow());
                }

                case "set_input_label":
                case "set_output_label":
                {
                    var index = GetRequiredIntArg(command, "index");
                    var label = GetRequiredStringArg(command, "label");
                    var level = NormalizeLevel(GetOptionalStringArg(command, "level") ?? VideoLevel);
                    var section = action == "set_input_label"
                        ? VideohubLabelSection.Input
                        : MapOutputLabelSection(level);

                    var labelMessage = new VideohubLabelsMessage(
                        section,
                        new Dictionary<int, string> { [index] = label });

                    await SendCommandAndWaitAckAsync(labelMessage, cancellationToken).ConfigureAwait(false);
                    return new CommandResult(command.Id, true, "Label update acknowledged.", _timeProvider.GetUtcNow());
                }

                default:
                    return new CommandResult(
                        command.Id,
                        false,
                        $"Unsupported command action '{command.Action}'.",
                        _timeProvider.GetUtcNow());
            }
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

    private async Task SendCommandAndWaitAckAsync(VideohubMessage message, CancellationToken cancellationToken)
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
            RemovePendingAck(tcs);
            throw new TimeoutException($"Timed out waiting for Videohub ACK after {_ackTimeout}.", ex);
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
        var pending = new MemoryStream();

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var read = await _transport.ReceiveAsync(receiveBuffer, cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    FailAllPendingAcks(new IOException("Videohub connection closed."));
                    break;
                }

                pending.Write(receiveBuffer, 0, read);
                var currentBytes = pending.ToArray();
                ReadOnlyMemory<byte> slice = currentBytes;

                while (_codec.TryDecode(ref slice, out var message))
                {
                    if (message is not null)
                    {
                        await HandleMessageAsync(message, cancellationToken).ConfigureAwait(false);
                    }
                }

                pending.SetLength(0);
                if (!slice.IsEmpty)
                {
                    pending.Write(slice.Span);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Expected on stop/dispose.
        }
        catch (Exception ex)
        {
            FailAllPendingAcks(ex);
        }
        finally
        {
            pending.Dispose();
        }
    }

    private async Task HandleMessageAsync(VideohubMessage message, CancellationToken cancellationToken)
    {
        switch (message)
        {
            case VideohubAckMessage:
                SettleNextPendingAck(null);
                break;

            case VideohubNakMessage:
                SettleNextPendingAck(new InvalidOperationException("Videohub rejected command with NAK."));
                break;

            case VideohubDeviceInfoMessage info:
                ApplyDeviceInfo(info);
                break;

            case VideohubLabelsMessage labels:
                ApplyLabels(labels);
                break;

            case VideohubRoutingMessage routing:
                var changedEvents = ApplyRouting(routing);
                foreach (var evt in changedEvents)
                {
                    await _eventBus.PublishAsync(evt, cancellationToken).ConfigureAwait(false);
                }
                break;

            case VideohubLocksMessage locks:
                ApplyLocks(locks);
                break;
        }
    }

    private void ApplyDeviceInfo(VideohubDeviceInfoMessage info)
    {
        lock (_stateLock)
        {
            EnsurePorts(RouterPortDirection.Input, VideoLevel, info.VideoInputs);
            EnsurePorts(RouterPortDirection.Output, VideoLevel, info.VideoOutputs);
            EnsurePorts(RouterPortDirection.Output, MonitoringLevel, info.VideoMonitoringOutputs);
            EnsurePorts(RouterPortDirection.Output, SerialLevel, info.SerialPorts);
        }
    }

    private void EnsurePorts(RouterPortDirection direction, string level, int? count)
    {
        if (count is null or <= 0)
        {
            return;
        }

        for (var i = 0; i < count.Value; i++)
        {
            var key = new PortKey(direction, level, i);
            if (!_ports.ContainsKey(key))
            {
                var defaultLabel = direction == RouterPortDirection.Input
                    ? $"Input {i + 1}"
                    : $"{level} {i + 1}";

                _ports[key] = new RouterPort(i, defaultLabel, direction, level, IsLocked: false);
            }
        }
    }

    private void ApplyLabels(VideohubLabelsMessage labels)
    {
        var (direction, level) = labels.Section switch
        {
            VideohubLabelSection.Input => (RouterPortDirection.Input, VideoLevel),
            VideohubLabelSection.Output => (RouterPortDirection.Output, VideoLevel),
            VideohubLabelSection.MonitoringOutput => (RouterPortDirection.Output, MonitoringLevel),
            VideohubLabelSection.SerialPort => (RouterPortDirection.Output, SerialLevel),
            _ => throw new ArgumentOutOfRangeException(nameof(labels.Section), labels.Section, null)
        };

        lock (_stateLock)
        {
            foreach (var (index, label) in labels.Labels)
            {
                var key = new PortKey(direction, level, index);
                if (_ports.TryGetValue(key, out var existing))
                {
                    _ports[key] = existing with { Label = label };
                }
                else
                {
                    _ports[key] = new RouterPort(index, label, direction, level, IsLocked: false);
                }
            }
        }
    }

    private List<CrosspointChangedEvent> ApplyRouting(VideohubRoutingMessage routing)
    {
        var level = routing.Section switch
        {
            VideohubRoutingSection.VideoOutput => VideoLevel,
            VideohubRoutingSection.VideoMonitoringOutput => MonitoringLevel,
            VideohubRoutingSection.SerialPort => SerialLevel,
            _ => throw new ArgumentOutOfRangeException(nameof(routing.Section), routing.Section, null)
        };

        var now = _timeProvider.GetUtcNow();
        var events = new List<CrosspointChangedEvent>();

        lock (_stateLock)
        {
            foreach (var (destination, source) in routing.Routes)
            {
                var key = new CrosspointKey(level, destination);
                _crosspoints.TryGetValue(key, out var previous);

                var isLocked = previous?.IsLocked ?? false;
                if (_ports.TryGetValue(new PortKey(RouterPortDirection.Output, level, destination), out var port))
                {
                    isLocked = port.IsLocked;
                }

                var updated = new Crosspoint(
                    DeviceId: _device.Id,
                    DestinationIndex: destination,
                    SourceIndex: source,
                    Level: level,
                    IsLocked: isLocked,
                    UpdatedAt: now);

                _crosspoints[key] = updated;

                if (previous is null || previous.SourceIndex != updated.SourceIndex || previous.IsLocked != updated.IsLocked)
                {
                    events.Add(new CrosspointChangedEvent(_device.Id, updated, now, previous));
                }
            }
        }

        return events;
    }

    private void ApplyLocks(VideohubLocksMessage locks)
    {
        var level = locks.Section switch
        {
            VideohubLockSection.VideoOutput => VideoLevel,
            VideohubLockSection.MonitoringOutput => MonitoringLevel,
            VideohubLockSection.SerialPort => SerialLevel,
            _ => throw new ArgumentOutOfRangeException(nameof(locks.Section), locks.Section, null)
        };

        lock (_stateLock)
        {
            foreach (var (index, state) in locks.Locks)
            {
                var isLocked = state is VideohubLockState.Locked or VideohubLockState.Owned;

                var portKey = new PortKey(RouterPortDirection.Output, level, index);
                if (_ports.TryGetValue(portKey, out var existingPort))
                {
                    _ports[portKey] = existingPort with { IsLocked = isLocked };
                }

                var xptKey = new CrosspointKey(level, index);
                if (_crosspoints.TryGetValue(xptKey, out var existingXpt))
                {
                    _crosspoints[xptKey] = existingXpt with { IsLocked = isLocked };
                }
            }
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
            FailAllPendingAcks(new IOException($"Videohub transport transitioned to {newState}."));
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
            // Event bus disposed during shutdown.
        }
    }

    private static string NormalizeLevel(string level)
    {
        if (string.Equals(level, VideoLevel, StringComparison.OrdinalIgnoreCase))
        {
            return VideoLevel;
        }
        if (string.Equals(level, MonitoringLevel, StringComparison.OrdinalIgnoreCase))
        {
            return MonitoringLevel;
        }
        if (string.Equals(level, SerialLevel, StringComparison.OrdinalIgnoreCase))
        {
            return SerialLevel;
        }

        throw new ArgumentOutOfRangeException(nameof(level), level, "Supported Videohub levels are 'Video', 'Monitoring', and 'Serial'.");
    }

    private static VideohubRoutingSection MapRoutingSection(string level) => level switch
    {
        VideoLevel => VideohubRoutingSection.VideoOutput,
        MonitoringLevel => VideohubRoutingSection.VideoMonitoringOutput,
        SerialLevel => VideohubRoutingSection.SerialPort,
        _ => throw new ArgumentOutOfRangeException(nameof(level), level, null)
    };

    private static VideohubLockSection MapLockSection(string level) => level switch
    {
        VideoLevel => VideohubLockSection.VideoOutput,
        MonitoringLevel => VideohubLockSection.MonitoringOutput,
        SerialLevel => VideohubLockSection.SerialPort,
        _ => throw new ArgumentOutOfRangeException(nameof(level), level, null)
    };

    private static VideohubLabelSection MapOutputLabelSection(string level) => level switch
    {
        VideoLevel => VideohubLabelSection.Output,
        MonitoringLevel => VideohubLabelSection.MonitoringOutput,
        SerialLevel => VideohubLabelSection.SerialPort,
        _ => throw new ArgumentOutOfRangeException(nameof(level), level, null)
    };

    private static int GetRequiredIntArg(Command command, string name)
    {
        if (command.Arguments is null || !command.Arguments.TryGetValue(name, out var raw) || raw is null)
        {
            throw new ArgumentException($"Command '{command.Action}' requires integer argument '{name}'.");
        }

        return Convert.ToInt32(raw, CultureInfo.InvariantCulture);
    }

    private static string GetRequiredStringArg(Command command, string name)
    {
        var value = GetOptionalStringArg(command, name);
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException($"Command '{command.Action}' requires string argument '{name}'.");
        }

        return value;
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
