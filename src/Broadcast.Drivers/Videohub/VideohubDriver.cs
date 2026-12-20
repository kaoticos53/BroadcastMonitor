using System.Globalization;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Core;
using Broadcast.Protocols.Videohub;

namespace Broadcast.Drivers.Videohub;

public sealed class VideohubDriver : IDeviceDriver, IRouterControl, IRouterLockControl
{
    public const int DefaultMaxInFlightCommands = 4;
    public static readonly TimeSpan DefaultAckTimeout = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan DefaultReconnectDelay = TimeSpan.FromMilliseconds(500);
    public const string ConnectionLostAlarmCode = "CONNECTION_LOST";

    private const string VideoLevel = "Video";
    private const string MonitoringLevel = "Monitoring";
    private const string SerialLevel = "Serial";

    private readonly ITransport _transport;
    private readonly IEventBus _eventBus;
    private readonly IProtocolCodec<VideohubMessage> _codec;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _ackTimeout;
    private readonly TimeSpan _reconnectDelay;
    private readonly int _maxInFlightCommands;

    private readonly object _stateLock = new();
    private readonly Dictionary<PortKey, RouterPort> _ports = new();
    private readonly Dictionary<CrosspointKey, Crosspoint> _crosspoints = new();
    private readonly Dictionary<string, Parameter> _parameters = new(StringComparer.Ordinal);
    private readonly Queue<PendingAck> _pendingAcks = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly SemaphoreSlim _inFlightSemaphore;

    private Device _device;
    private ConnectionState _lastConnectionState;
    private Alarm? _connectionLostAlarm;
    private CancellationTokenSource? _loopCts;
    private Task? _readLoopTask;
    private int _disposed;

    public VideohubDriver(
        Device device,
        ITransport transport,
        IEventBus eventBus,
        IProtocolCodec<VideohubMessage>? codec = null,
        TimeProvider? timeProvider = null,
        TimeSpan? ackTimeout = null,
        int maxInFlightCommands = DefaultMaxInFlightCommands,
        TimeSpan? reconnectDelay = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(eventBus);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxInFlightCommands);

        _device = device;
        _transport = transport;
        _eventBus = eventBus;
        _codec = codec ?? new VideohubCodec();
        _timeProvider = timeProvider ?? TimeProvider.System;
        _ackTimeout = ackTimeout ?? DefaultAckTimeout;
        _reconnectDelay = reconnectDelay ?? DefaultReconnectDelay;
        _maxInFlightCommands = maxInFlightCommands;
        _inFlightSemaphore = new SemaphoreSlim(_maxInFlightCommands, _maxInFlightCommands);
        _lastConnectionState = transport.State;

        if (_ackTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(ackTimeout), "ackTimeout must be greater than zero.");
        }

        if (_reconnectDelay <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(reconnectDelay), "reconnectDelay must be greater than zero.");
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
        var results = await RouteMultipleAsync(
                new Dictionary<int, int> { [destinationIndex] = sourceIndex },
                level,
                ignoreLock: false,
                cancellationToken)
            .ConfigureAwait(false);

        return results[0];
    }

    public Task<Crosspoint> TakeAsync(
        int destinationIndex,
        int sourceIndex,
        string level = VideoLevel,
        CancellationToken cancellationToken = default) =>
        RouteAsync(destinationIndex, sourceIndex, level, cancellationToken);

    public async Task<Crosspoint> SetOutputLockAsync(
        int destinationIndex,
        bool isLocked,
        string level = VideoLevel,
        bool forceUnlock = false,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        ArgumentOutOfRangeException.ThrowIfNegative(destinationIndex);

        var normalizedLevel = NormalizeLevel(level);
        var lockState = isLocked
            ? VideohubLockState.Owned
            : forceUnlock
                ? VideohubLockState.ForceUnlock
                : VideohubLockState.Unlocked;

        var lockMessage = new VideohubLocksMessage(
            MapLockSection(normalizedLevel),
            new Dictionary<int, VideohubLockState> { [destinationIndex] = lockState });

        await SendCommandAndWaitAckAsync(lockMessage, cancellationToken).ConfigureAwait(false);

        var key = new CrosspointKey(normalizedLevel, destinationIndex);
        lock (_stateLock)
        {
            if (_crosspoints.TryGetValue(key, out var current))
            {
                return current.IsLocked == isLocked
                    ? current
                    : current with { IsLocked = isLocked, UpdatedAt = _timeProvider.GetUtcNow() };
            }

            return new Crosspoint(
                DeviceId: _device.Id,
                DestinationIndex: destinationIndex,
                SourceIndex: 0,
                Level: normalizedLevel,
                IsLocked: isLocked,
                UpdatedAt: _timeProvider.GetUtcNow());
        }
    }

    public async Task<IReadOnlyList<Crosspoint>> RouteMultipleAsync(
        IReadOnlyDictionary<int, int> routes,
        string level = VideoLevel,
        bool ignoreLock = false,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        ArgumentNullException.ThrowIfNull(routes);

        if (routes.Count == 0)
        {
            return Array.Empty<Crosspoint>();
        }

        var normalizedLevel = NormalizeLevel(level);
        var section = MapRoutingSection(normalizedLevel);

        foreach (var (destinationIndex, sourceIndex) in routes)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(destinationIndex);
            ArgumentOutOfRangeException.ThrowIfNegative(sourceIndex);

            if (!ignoreLock)
            {
                var key = new CrosspointKey(normalizedLevel, destinationIndex);
                lock (_stateLock)
                {
                    if (_crosspoints.TryGetValue(key, out var current) && current.IsLocked)
                    {
                        throw new InvalidOperationException(
                            $"Destination {destinationIndex} on level '{normalizedLevel}' is locked.");
                    }
                }
            }
        }

        var message = new VideohubRoutingMessage(section, new Dictionary<int, int>(routes));
        await SendCommandAndWaitAckAsync(message, cancellationToken).ConfigureAwait(false);

        var now = _timeProvider.GetUtcNow();
        var results = new List<Crosspoint>(routes.Count);

        lock (_stateLock)
        {
            foreach (var (destinationIndex, sourceIndex) in routes.OrderBy(r => r.Key))
            {
                var key = new CrosspointKey(normalizedLevel, destinationIndex);
                if (_crosspoints.TryGetValue(key, out var confirmed))
                {
                    results.Add(confirmed);
                }
                else
                {
                    results.Add(new Crosspoint(
                        DeviceId: _device.Id,
                        DestinationIndex: destinationIndex,
                        SourceIndex: sourceIndex,
                        Level: normalizedLevel,
                        IsLocked: false,
                        UpdatedAt: now));
                }
            }
        }

        return results;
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
                    var ignoreLock = GetOptionalBoolArg(command, "ignoreLock");
                    var crosspoints = await RouteMultipleAsync(
                            new Dictionary<int, int> { [destination] = source },
                            level,
                            ignoreLock,
                            cancellationToken)
                        .ConfigureAwait(false);
                    var crosspoint = crosspoints[0];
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
                case "set_serial_label":
                {
                    var index = GetRequiredIntArg(command, "index");
                    var label = GetRequiredStringArg(command, "label");
                    var section = action switch
                    {
                        "set_input_label" => VideohubLabelSection.Input,
                        "set_serial_label" => VideohubLabelSection.SerialPort,
                        _ => MapOutputLabelSection(NormalizeLevel(GetOptionalStringArg(command, "level") ?? VideoLevel))
                    };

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
        _inFlightSemaphore.Dispose();
    }

    private async Task SendCommandAndWaitAckAsync(VideohubMessage message, CancellationToken cancellationToken)
    {
        var payload = _codec.Encode(message);

        await _inFlightSemaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        var pendingAck = new PendingAck(ReleaseInFlightSlot);

        await _sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            lock (_stateLock)
            {
                _pendingAcks.Enqueue(pendingAck);
            }

            try
            {
                await _transport.SendAsync(payload, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                RemovePendingAck(pendingAck);
                pendingAck.ReleaseSlotOnce();
                throw;
            }
        }
        catch
        {
            pendingAck.ReleaseSlotOnce();
            throw;
        }
        finally
        {
            _sendLock.Release();
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(_ackTimeout);

        try
        {
            await pendingAck.Tcs.Task.WaitAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested && timeoutCts.IsCancellationRequested)
        {
            var timeoutEx = new TimeoutException($"Timed out waiting for Videohub ACK after {_ackTimeout}.", ex);
            FailAllPendingAcks(timeoutEx);
            throw timeoutEx;
        }
        catch
        {
            RemovePendingAck(pendingAck);
            pendingAck.ReleaseSlotOnce();
            throw;
        }
    }

    private void ReleaseInFlightSlot()
    {
        try
        {
            _inFlightSemaphore.Release();
        }
        catch (ObjectDisposedException)
        {
            // Driver disposed while a command was settling.
        }
    }

    private async Task RunReadLoopAsync(CancellationToken cancellationToken)
    {
        var receiveBuffer = new byte[4096];
        using var pending = new MemoryStream();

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
                // Idle TCP connection with no incoming frames during ReadTimeout is expected.
                continue;
            }
            catch (Exception ex) when (ex is IOException or System.Net.Sockets.SocketException or InvalidOperationException)
            {
                FailAllPendingAcks(ex);
                pending.SetLength(0);
                await HandleConnectionDropAndReconnectAsync(ex.Message, cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (read == 0)
            {
                var closeEx = new IOException("Videohub connection closed by remote host.");
                FailAllPendingAcks(closeEx);
                pending.SetLength(0);
                await HandleConnectionDropAndReconnectAsync(closeEx.Message, cancellationToken).ConfigureAwait(false);
                continue;
            }

            pending.Write(receiveBuffer, 0, read);
            var currentBytes = pending.ToArray();
            ReadOnlyMemory<byte> slice = currentBytes;

            try
            {
                while (_codec.TryDecode(ref slice, out var message))
                {
                    if (message is not null)
                    {
                        await HandleMessageAsync(message, cancellationToken).ConfigureAwait(false);
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            pending.SetLength(0);
            if (!slice.IsEmpty)
            {
                pending.Write(slice.Span);
            }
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
                message: $"Videohub TCP connection lost: {reason}",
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
            // Event bus disposed during shutdown.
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
            // Event bus disposed during shutdown.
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
                var infoEvents = ApplyDeviceInfo(info);
                foreach (var evt in infoEvents)
                {
                    await _eventBus.PublishAsync(evt, cancellationToken).ConfigureAwait(false);
                }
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
                var lockEvents = ApplyLocks(locks);
                foreach (var evt in lockEvents)
                {
                    await _eventBus.PublishAsync(evt, cancellationToken).ConfigureAwait(false);
                }
                break;

            case VideohubStatusMessage status:
                var statusEvents = ApplyStatuses(status);
                foreach (var evt in statusEvents)
                {
                    await _eventBus.PublishAsync(evt, cancellationToken).ConfigureAwait(false);
                }
                break;
        }
    }

    private List<ParameterChangedEvent> ApplyDeviceInfo(VideohubDeviceInfoMessage info)
    {
        var now = _timeProvider.GetUtcNow();
        var events = new List<ParameterChangedEvent>();

        lock (_stateLock)
        {
            EnsurePorts(RouterPortDirection.Input, VideoLevel, info.VideoInputs);
            EnsurePorts(RouterPortDirection.Output, VideoLevel, info.VideoOutputs);
            EnsurePorts(RouterPortDirection.Output, MonitoringLevel, info.VideoMonitoringOutputs);
            EnsurePorts(RouterPortDirection.Output, SerialLevel, info.SerialPorts);

            if (info.ModelName is not null)
            {
                AddParameterIfChanged(events, "model_name", "Model Name", info.ModelName, null, now);
            }
            if (info.VideoInputs is not null)
            {
                AddParameterIfChanged(events, "video_inputs", "Video Inputs", info.VideoInputs.Value, null, now);
            }
            if (info.VideoOutputs is not null)
            {
                AddParameterIfChanged(events, "video_outputs", "Video Outputs", info.VideoOutputs.Value, null, now);
            }
            if (info.VideoMonitoringOutputs is not null)
            {
                AddParameterIfChanged(events, "video_monitoring_outputs", "Monitoring Outputs", info.VideoMonitoringOutputs.Value, null, now);
            }
            if (info.SerialPorts is not null)
            {
                AddParameterIfChanged(events, "serial_ports", "Serial Ports", info.SerialPorts.Value, null, now);
            }
        }

        return events;
    }

    private List<ParameterChangedEvent> ApplyStatuses(VideohubStatusMessage status)
    {
        var prefix = status.Section switch
        {
            VideohubStatusSection.VideoInput => "input",
            VideohubStatusSection.VideoOutput => "output",
            VideohubStatusSection.SerialPort => "serial",
            _ => throw new ArgumentOutOfRangeException(nameof(status.Section), status.Section, null)
        };

        var labelPrefix = status.Section switch
        {
            VideohubStatusSection.VideoInput => "Input",
            VideohubStatusSection.VideoOutput => "Output",
            VideohubStatusSection.SerialPort => "Serial",
            _ => throw new ArgumentOutOfRangeException(nameof(status.Section), status.Section, null)
        };

        var now = _timeProvider.GetUtcNow();
        var events = new List<ParameterChangedEvent>();

        lock (_stateLock)
        {
            foreach (var (index, value) in status.Statuses)
            {
                var paramId = $"{prefix}_{index}_status";
                var paramName = $"{labelPrefix} {index + 1} Status";
                AddParameterIfChanged(events, paramId, paramName, value, null, now);
            }
        }

        return events;
    }

    private void AddParameterIfChanged(
        List<ParameterChangedEvent> events,
        string parameterId,
        string name,
        object? value,
        string? unit,
        DateTimeOffset timestamp)
    {
        _parameters.TryGetValue(parameterId, out var previous);
        var updated = new Parameter(_device.Id, parameterId, name, value, timestamp, unit, IsValid: true);
        _parameters[parameterId] = updated;

        if (previous is null || !Equals(previous.Value, updated.Value))
        {
            events.Add(new ParameterChangedEvent(_device.Id, updated, timestamp, previous));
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

    private List<CrosspointChangedEvent> ApplyLocks(VideohubLocksMessage locks)
    {
        var level = locks.Section switch
        {
            VideohubLockSection.VideoOutput => VideoLevel,
            VideohubLockSection.MonitoringOutput => MonitoringLevel,
            VideohubLockSection.SerialPort => SerialLevel,
            _ => throw new ArgumentOutOfRangeException(nameof(locks.Section), locks.Section, null)
        };

        var now = _timeProvider.GetUtcNow();
        var events = new List<CrosspointChangedEvent>();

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
                if (_crosspoints.TryGetValue(xptKey, out var existingXpt) && existingXpt.IsLocked != isLocked)
                {
                    var updated = existingXpt with { IsLocked = isLocked, UpdatedAt = now };
                    _crosspoints[xptKey] = updated;
                    events.Add(new CrosspointChangedEvent(_device.Id, updated, now, existingXpt));
                }
            }
        }

        return events;
    }

    private void SettleNextPendingAck(Exception? error)
    {
        PendingAck? pending = null;
        lock (_stateLock)
        {
            if (_pendingAcks.Count > 0)
            {
                pending = _pendingAcks.Dequeue();
            }
        }

        if (pending is null)
        {
            return;
        }

        pending.ReleaseSlotOnce();

        if (error is null)
        {
            pending.Tcs.TrySetResult();
        }
        else
        {
            pending.Tcs.TrySetException(error);
        }
    }

    private void RemovePendingAck(PendingAck target)
    {
        lock (_stateLock)
        {
            if (_pendingAcks.Count == 0)
            {
                return;
            }

            var remaining = new Queue<PendingAck>(_pendingAcks.Count);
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
        List<PendingAck> pending;
        lock (_stateLock)
        {
            pending = new List<PendingAck>(_pendingAcks);
            _pendingAcks.Clear();
        }

        foreach (var item in pending)
        {
            item.ReleaseSlotOnce();
            item.Tcs.TrySetException(exception);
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

    private static bool GetOptionalBoolArg(Command command, string name)
    {
        if (command.Arguments is null || !command.Arguments.TryGetValue(name, out var raw) || raw is null)
        {
            return false;
        }

        if (raw is bool b)
        {
            return b;
        }

        return bool.TryParse(Convert.ToString(raw, CultureInfo.InvariantCulture), out var parsed) && parsed;
    }

    private sealed class PendingAck(Action releaseSlot)
    {
        private int _released;

        public TaskCompletionSource Tcs { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void ReleaseSlotOnce()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                releaseSlot();
            }
        }
    }

    private readonly record struct PortKey(RouterPortDirection Direction, string Level, int Index);
    private readonly record struct CrosspointKey(string Level, int DestinationIndex);
}
