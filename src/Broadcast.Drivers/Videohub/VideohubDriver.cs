using System.Globalization;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Core;
using Broadcast.Protocols.Videohub;

namespace Broadcast.Drivers.Videohub;

public sealed class VideohubDriver : IDeviceDriver, IRouterControl, IRouterLockControl, IRouterConfigurationControl, ITelemetryProvider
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
    private readonly Dictionary<int, bool> _outputTakeModes = new();
    private readonly Dictionary<int, PortHardwareStatus> _videoInputStatuses = new();
    private readonly Dictionary<int, PortHardwareStatus> _videoOutputStatuses = new();
    private readonly Dictionary<int, SerialPortDirection> _serialPortDirections = new();
    private readonly Dictionary<int, RouterLockOwnership> _videoOutputLocks = new();
    private readonly Dictionary<int, RouterLockOwnership> _monitoringOutputLocks = new();
    private readonly Dictionary<int, RouterLockOwnership> _serialPortLocks = new();
    private readonly Queue<PendingAck> _pendingAcks = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly SemaphoreSlim _inFlightSemaphore;

    private Device _device;
    private string? _modelName;
    private string? _friendlyName;
    private string? _protocolVersion;
    private int _videoInputs;
    private int _videoOutputs;
    private int _videoMonitoringOutputs;
    private int _serialPorts;
    private bool _takeMode;
    private bool _initialDumpCompleted;
    private DateTimeOffset _lastConfigUpdatedAt;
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

    public Task<IReadOnlyList<Parameter>> PollParametersAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var now = _timeProvider.GetUtcNow();
        lock (_stateLock)
        {
            if (_modelName is not null && !_parameters.ContainsKey("model_name"))
            {
                _parameters["model_name"] = new Parameter(_device.Id, "model_name", "Model Name", _modelName, now, null, IsValid: true, Category: "Hardware");
            }

            if (_protocolVersion is not null && !_parameters.ContainsKey("protocol_version"))
            {
                _parameters["protocol_version"] = new Parameter(_device.Id, "protocol_version", "Protocol Version", _protocolVersion, now, null, IsValid: true, Category: "Hardware");
            }

            if (!_parameters.ContainsKey("take_mode"))
            {
                _parameters["take_mode"] = new Parameter(_device.Id, "take_mode", "Take Mode", _takeMode, now, null, IsValid: true, Category: "Hardware");
            }

            var lockedCount = CountLockedOutputsUnlocked();
            _parameters["locked_outputs"] = new Parameter(_device.Id, "locked_outputs", "Locked Outputs", lockedCount, now, null, IsValid: true, Category: "Hardware");

            IReadOnlyList<Parameter> snapshot = _parameters.Values
                .OrderBy(p => p.Id, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            return Task.FromResult(snapshot);
        }
    }

    public Task<RouterConfigurationSnapshot> GetConfigurationAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_stateLock)
        {
            return Task.FromResult(BuildConfigurationSnapshotUnlocked());
        }
    }

    public async Task SetPortLabelAsync(
        RouterPortDirection direction,
        int index,
        string label,
        string level = VideoLevel,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentNullException.ThrowIfNull(label);
        if (label.Contains('\r') || label.Contains('\n'))
        {
            throw new ArgumentException("Port label cannot contain newline characters.", nameof(label));
        }

        var normalizedLevel = NormalizeLevel(level);
        if (direction == RouterPortDirection.Input && normalizedLevel != VideoLevel)
        {
            throw new ArgumentOutOfRangeException(nameof(level), level, "Input labels are only supported on level 'Video'.");
        }

        lock (_stateLock)
        {
            var maxCount = (direction, normalizedLevel) switch
            {
                (RouterPortDirection.Input, VideoLevel) => _videoInputs,
                (RouterPortDirection.Output, VideoLevel) => _videoOutputs,
                (RouterPortDirection.Output, MonitoringLevel) => _videoMonitoringOutputs,
                (RouterPortDirection.Output, SerialLevel) => _serialPorts,
                _ => 0
            };

            if (maxCount > 0 && index >= maxCount)
            {
                throw new ArgumentOutOfRangeException(nameof(index), index, $"Port index must be less than {maxCount} for {direction}/{normalizedLevel}.");
            }
        }

        var section = direction == RouterPortDirection.Input
            ? VideohubLabelSection.Input
            : MapOutputLabelSection(normalizedLevel);

        var message = new VideohubLabelsMessage(
            section,
            new Dictionary<int, string> { [index] = label });

        await SendCommandAndWaitAckAsync(message, cancellationToken).ConfigureAwait(false);

        RouterInventoryChangedEvent? inventoryEvent = null;
        var now = _timeProvider.GetUtcNow();
        lock (_stateLock)
        {
            var key = new PortKey(direction, normalizedLevel, index);
            if (_ports.TryGetValue(key, out var existing))
            {
                if (!string.Equals(existing.Label, label, StringComparison.Ordinal))
                {
                    _ports[key] = existing with { Label = label };
                    inventoryEvent = new RouterInventoryChangedEvent(_device.Id, BuildPortsSnapshotUnlocked(), now);
                }
            }
            else
            {
                _ports[key] = new RouterPort(index, label, direction, normalizedLevel, IsLocked: false, LockOwnership: RouterLockOwnership.Unlocked);
                inventoryEvent = new RouterInventoryChangedEvent(_device.Id, BuildPortsSnapshotUnlocked(), now);
            }
        }

        if (inventoryEvent is not null)
        {
            await _eventBus.PublishAsync(inventoryEvent, cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task<RouterConfigurationSnapshot> SetTakeModeAsync(
        bool enabled,
        int? outputIndex = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        if (outputIndex.HasValue)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(outputIndex.Value);
            lock (_stateLock)
            {
                if (_videoOutputs > 0 && outputIndex.Value >= _videoOutputs)
                {
                    throw new ArgumentOutOfRangeException(nameof(outputIndex), outputIndex.Value, $"Output index must be less than {_videoOutputs}.");
                }
            }
        }

        var message = outputIndex.HasValue
            ? new VideohubConfigurationMessage(null, new Dictionary<int, bool> { [outputIndex.Value] = enabled })
            : new VideohubConfigurationMessage(enabled, new Dictionary<int, bool>());

        await SendCommandAndWaitAckAsync(message, cancellationToken).ConfigureAwait(false);

        var now = _timeProvider.GetUtcNow();
        var paramEvents = new List<ParameterChangedEvent>();
        RouterConfigurationSnapshot snapshot;

        lock (_stateLock)
        {
            if (outputIndex.HasValue)
            {
                _outputTakeModes[outputIndex.Value] = enabled;
            }
            else
            {
                _takeMode = enabled;
                AddParameterIfChanged(paramEvents, "take_mode", "Take Mode", enabled, null, now);
            }

            _lastConfigUpdatedAt = now;
            snapshot = BuildConfigurationSnapshotUnlocked();
        }

        foreach (var paramEvt in paramEvents)
        {
            await _eventBus.PublishAsync(paramEvt, cancellationToken).ConfigureAwait(false);
        }

        await _eventBus.PublishAsync(new RouterConfigurationChangedEvent(_device.Id, snapshot, now), cancellationToken).ConfigureAwait(false);
        return snapshot;
    }

    public async Task<RouterConfigurationSnapshot> SetSerialPortDirectionAsync(
        int portIndex,
        SerialPortDirection direction,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        ArgumentOutOfRangeException.ThrowIfNegative(portIndex);

        lock (_stateLock)
        {
            if (_serialPorts > 0 && portIndex >= _serialPorts)
            {
                throw new ArgumentOutOfRangeException(nameof(portIndex), portIndex, $"Serial port index must be less than {_serialPorts}.");
            }
        }

        var message = new VideohubSerialDirectionsMessage(
            new Dictionary<int, SerialPortDirection> { [portIndex] = direction });

        await SendCommandAndWaitAckAsync(message, cancellationToken).ConfigureAwait(false);

        var now = _timeProvider.GetUtcNow();
        RouterConfigurationSnapshot snapshot;
        lock (_stateLock)
        {
            _serialPortDirections[portIndex] = direction;
            _lastConfigUpdatedAt = now;
            snapshot = BuildConfigurationSnapshotUnlocked();
        }

        await _eventBus.PublishAsync(new RouterConfigurationChangedEvent(_device.Id, snapshot, now), cancellationToken).ConfigureAwait(false);
        return snapshot;
    }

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

        var now = _timeProvider.GetUtcNow();
        var ownership = MapOwnership(lockState);
        var paramEvents = new List<ParameterChangedEvent>();
        RouterConfigurationSnapshot configSnapshot;
        Crosspoint result;

        var key = new CrosspointKey(normalizedLevel, destinationIndex);
        var portKey = new PortKey(RouterPortDirection.Output, normalizedLevel, destinationIndex);
        lock (_stateLock)
        {
            var lockDict = GetLockDictionaryUnlocked(normalizedLevel);
            lockDict[destinationIndex] = ownership;

            if (_ports.TryGetValue(portKey, out var existingPort))
            {
                _ports[portKey] = existingPort with { IsLocked = isLocked, LockOwnership = ownership };
            }

            if (_crosspoints.TryGetValue(key, out var current))
            {
                result = current.IsLocked == isLocked && current.LockOwnership == ownership
                    ? current
                    : current with { IsLocked = isLocked, LockOwnership = ownership, UpdatedAt = now };
                _crosspoints[key] = result;
            }
            else
            {
                result = new Crosspoint(
                    DeviceId: _device.Id,
                    DestinationIndex: destinationIndex,
                    SourceIndex: 0,
                    Level: normalizedLevel,
                    IsLocked: isLocked,
                    UpdatedAt: now,
                    LockOwnership: ownership);
            }

            AddParameterIfChanged(paramEvents, "locked_outputs", "Locked Outputs", CountLockedOutputsUnlocked(), null, now);
            _lastConfigUpdatedAt = now;
            configSnapshot = BuildConfigurationSnapshotUnlocked();
        }

        foreach (var paramEvt in paramEvents)
        {
            await _eventBus.PublishAsync(paramEvt, cancellationToken).ConfigureAwait(false);
        }

        await _eventBus.PublishAsync(new RouterConfigurationChangedEvent(_device.Id, configSnapshot, now), cancellationToken).ConfigureAwait(false);
        return result;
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

            case VideohubProtocolPreambleMessage preamble:
                await ApplyProtocolPreambleAsync(preamble, cancellationToken).ConfigureAwait(false);
                break;

            case VideohubEndPreludeMessage:
                await ApplyEndPreludeAsync(cancellationToken).ConfigureAwait(false);
                break;

            case VideohubConfigurationMessage config:
                await ApplyConfigurationAsync(config, cancellationToken).ConfigureAwait(false);
                break;

            case VideohubSerialDirectionsMessage serialDirections:
                await ApplySerialDirectionsAsync(serialDirections, cancellationToken).ConfigureAwait(false);
                break;

            case VideohubDeviceInfoMessage info:
                var (infoEvents, infoConfigEvent) = ApplyDeviceInfo(info);
                foreach (var evt in infoEvents)
                {
                    await _eventBus.PublishAsync(evt, cancellationToken).ConfigureAwait(false);
                }
                if (infoConfigEvent is not null)
                {
                    await _eventBus.PublishAsync(infoConfigEvent, cancellationToken).ConfigureAwait(false);
                }
                break;

            case VideohubLabelsMessage labels:
                var inventoryEvent = ApplyLabels(labels);
                if (inventoryEvent is not null)
                {
                    await _eventBus.PublishAsync(inventoryEvent, cancellationToken).ConfigureAwait(false);
                }
                break;

            case VideohubRoutingMessage routing:
                var changedEvents = ApplyRouting(routing);
                foreach (var evt in changedEvents)
                {
                    await _eventBus.PublishAsync(evt, cancellationToken).ConfigureAwait(false);
                }
                break;

            case VideohubLocksMessage locks:
                var (lockEvents, lockParamEvents, lockConfigEvent) = ApplyLocks(locks);
                foreach (var evt in lockEvents)
                {
                    await _eventBus.PublishAsync(evt, cancellationToken).ConfigureAwait(false);
                }
                foreach (var paramEvt in lockParamEvents)
                {
                    await _eventBus.PublishAsync(paramEvt, cancellationToken).ConfigureAwait(false);
                }
                if (lockConfigEvent is not null)
                {
                    await _eventBus.PublishAsync(lockConfigEvent, cancellationToken).ConfigureAwait(false);
                }
                break;

            case VideohubStatusMessage status:
                var (statusEvents, statusConfigEvent) = ApplyStatuses(status);
                foreach (var evt in statusEvents)
                {
                    await _eventBus.PublishAsync(evt, cancellationToken).ConfigureAwait(false);
                }
                if (statusConfigEvent is not null)
                {
                    await _eventBus.PublishAsync(statusConfigEvent, cancellationToken).ConfigureAwait(false);
                }
                break;
        }
    }

    private async Task ApplyProtocolPreambleAsync(VideohubProtocolPreambleMessage preamble, CancellationToken cancellationToken)
    {
        var now = _timeProvider.GetUtcNow();
        var paramEvents = new List<ParameterChangedEvent>();
        RouterConfigurationSnapshot snapshot;

        lock (_stateLock)
        {
            _protocolVersion = preamble.Version;
            AddParameterIfChanged(paramEvents, "protocol_version", "Protocol Version", preamble.Version, null, now);
            _lastConfigUpdatedAt = now;
            snapshot = BuildConfigurationSnapshotUnlocked();
        }

        foreach (var paramEvt in paramEvents)
        {
            await _eventBus.PublishAsync(paramEvt, cancellationToken).ConfigureAwait(false);
        }

        await _eventBus.PublishAsync(new RouterConfigurationChangedEvent(_device.Id, snapshot, now), cancellationToken).ConfigureAwait(false);
    }

    private async Task ApplyEndPreludeAsync(CancellationToken cancellationToken)
    {
        var now = _timeProvider.GetUtcNow();
        RouterConfigurationSnapshot snapshot;

        lock (_stateLock)
        {
            _initialDumpCompleted = true;
            _lastConfigUpdatedAt = now;
            snapshot = BuildConfigurationSnapshotUnlocked();
        }

        await _eventBus.PublishAsync(new RouterConfigurationChangedEvent(_device.Id, snapshot, now), cancellationToken).ConfigureAwait(false);
    }

    private async Task ApplyConfigurationAsync(VideohubConfigurationMessage config, CancellationToken cancellationToken)
    {
        var now = _timeProvider.GetUtcNow();
        var paramEvents = new List<ParameterChangedEvent>();
        RouterConfigurationSnapshot snapshot;

        lock (_stateLock)
        {
            if (config.GlobalTakeMode.HasValue)
            {
                _takeMode = config.GlobalTakeMode.Value;
                AddParameterIfChanged(paramEvents, "take_mode", "Take Mode", _takeMode, null, now);
            }

            foreach (var (idx, enabled) in config.OutputTakeModes)
            {
                _outputTakeModes[idx] = enabled;
            }

            _lastConfigUpdatedAt = now;
            snapshot = BuildConfigurationSnapshotUnlocked();
        }

        foreach (var paramEvt in paramEvents)
        {
            await _eventBus.PublishAsync(paramEvt, cancellationToken).ConfigureAwait(false);
        }

        await _eventBus.PublishAsync(new RouterConfigurationChangedEvent(_device.Id, snapshot, now), cancellationToken).ConfigureAwait(false);
    }

    private async Task ApplySerialDirectionsAsync(VideohubSerialDirectionsMessage serialDirections, CancellationToken cancellationToken)
    {
        var now = _timeProvider.GetUtcNow();
        RouterConfigurationSnapshot snapshot;

        lock (_stateLock)
        {
            foreach (var (idx, dir) in serialDirections.Directions)
            {
                _serialPortDirections[idx] = dir;
            }

            _lastConfigUpdatedAt = now;
            snapshot = BuildConfigurationSnapshotUnlocked();
        }

        await _eventBus.PublishAsync(new RouterConfigurationChangedEvent(_device.Id, snapshot, now), cancellationToken).ConfigureAwait(false);
    }

    private (List<ParameterChangedEvent> ParamEvents, RouterConfigurationChangedEvent? ConfigEvent) ApplyDeviceInfo(VideohubDeviceInfoMessage info)
    {
        var now = _timeProvider.GetUtcNow();
        var events = new List<ParameterChangedEvent>();
        RouterConfigurationChangedEvent? configEvent;

        lock (_stateLock)
        {
            EnsurePorts(RouterPortDirection.Input, VideoLevel, info.VideoInputs);
            EnsurePorts(RouterPortDirection.Output, VideoLevel, info.VideoOutputs);
            EnsurePorts(RouterPortDirection.Output, MonitoringLevel, info.VideoMonitoringOutputs);
            EnsurePorts(RouterPortDirection.Output, SerialLevel, info.SerialPorts);

            if (info.ModelName is not null)
            {
                _modelName = info.ModelName;
                AddParameterIfChanged(events, "model_name", "Model Name", info.ModelName, null, now);
            }
            if (info.Attributes.TryGetValue("Friendly name", out var friendlyName))
            {
                _friendlyName = friendlyName;
            }
            if (info.VideoInputs is not null)
            {
                _videoInputs = info.VideoInputs.Value;
                AddParameterIfChanged(events, "video_inputs", "Video Inputs", info.VideoInputs.Value, null, now);
            }
            if (info.VideoOutputs is not null)
            {
                _videoOutputs = info.VideoOutputs.Value;
                AddParameterIfChanged(events, "video_outputs", "Video Outputs", info.VideoOutputs.Value, null, now);
            }
            if (info.VideoMonitoringOutputs is not null)
            {
                _videoMonitoringOutputs = info.VideoMonitoringOutputs.Value;
                AddParameterIfChanged(events, "video_monitoring_outputs", "Monitoring Outputs", info.VideoMonitoringOutputs.Value, null, now);
            }
            if (info.SerialPorts is not null)
            {
                _serialPorts = info.SerialPorts.Value;
                AddParameterIfChanged(events, "serial_ports", "Serial Ports", info.SerialPorts.Value, null, now);
            }

            _lastConfigUpdatedAt = now;
            configEvent = new RouterConfigurationChangedEvent(_device.Id, BuildConfigurationSnapshotUnlocked(), now);
        }

        return (events, configEvent);
    }

    private (List<ParameterChangedEvent> ParamEvents, RouterConfigurationChangedEvent? ConfigEvent) ApplyStatuses(VideohubStatusMessage status)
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
        RouterConfigurationChangedEvent? configEvent = null;

        lock (_stateLock)
        {
            var configChanged = false;
            foreach (var (index, value) in status.Statuses)
            {
                var paramId = $"{prefix}_{index}_status";
                var paramName = $"{labelPrefix} {index + 1} Status";
                AddParameterIfChanged(events, paramId, paramName, value, null, now);

                if (status.Section == VideohubStatusSection.VideoInput)
                {
                    var mapped = ParsePortHardwareStatus(value);
                    if (!_videoInputStatuses.TryGetValue(index, out var prev) || prev != mapped)
                    {
                        _videoInputStatuses[index] = mapped;
                        configChanged = true;
                    }
                }
                else if (status.Section == VideohubStatusSection.VideoOutput)
                {
                    var mapped = ParsePortHardwareStatus(value);
                    if (!_videoOutputStatuses.TryGetValue(index, out var prev) || prev != mapped)
                    {
                        _videoOutputStatuses[index] = mapped;
                        configChanged = true;
                    }
                }
            }

            if (configChanged)
            {
                _lastConfigUpdatedAt = now;
                configEvent = new RouterConfigurationChangedEvent(_device.Id, BuildConfigurationSnapshotUnlocked(), now);
            }
        }

        return (events, configEvent);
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

    private RouterInventoryChangedEvent? ApplyLabels(VideohubLabelsMessage labels)
    {
        var (direction, level) = labels.Section switch
        {
            VideohubLabelSection.Input => (RouterPortDirection.Input, VideoLevel),
            VideohubLabelSection.Output => (RouterPortDirection.Output, VideoLevel),
            VideohubLabelSection.MonitoringOutput => (RouterPortDirection.Output, MonitoringLevel),
            VideohubLabelSection.SerialPort => (RouterPortDirection.Output, SerialLevel),
            _ => throw new ArgumentOutOfRangeException(nameof(labels.Section), labels.Section, null)
        };

        var now = _timeProvider.GetUtcNow();
        lock (_stateLock)
        {
            var changed = false;
            foreach (var (index, label) in labels.Labels)
            {
                var key = new PortKey(direction, level, index);
                if (_ports.TryGetValue(key, out var existing))
                {
                    if (!string.Equals(existing.Label, label, StringComparison.Ordinal))
                    {
                        _ports[key] = existing with { Label = label };
                        changed = true;
                    }
                }
                else
                {
                    _ports[key] = new RouterPort(index, label, direction, level, IsLocked: false, LockOwnership: RouterLockOwnership.Unlocked);
                    changed = true;
                }
            }

            return changed
                ? new RouterInventoryChangedEvent(_device.Id, BuildPortsSnapshotUnlocked(), now)
                : null;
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
            var lockDict = GetLockDictionaryUnlocked(level);
            foreach (var (destination, source) in routing.Routes)
            {
                var key = new CrosspointKey(level, destination);
                _crosspoints.TryGetValue(key, out var previous);

                var ownership = lockDict.TryGetValue(destination, out var knownOwnership)
                    ? knownOwnership
                    : previous?.LockOwnership ?? RouterLockOwnership.Unlocked;
                var isLocked = ownership != RouterLockOwnership.Unlocked;

                if (_ports.TryGetValue(new PortKey(RouterPortDirection.Output, level, destination), out var port))
                {
                    isLocked = port.IsLocked;
                    ownership = port.LockOwnership;
                }

                var updated = new Crosspoint(
                    DeviceId: _device.Id,
                    DestinationIndex: destination,
                    SourceIndex: source,
                    Level: level,
                    IsLocked: isLocked,
                    UpdatedAt: now,
                    LockOwnership: ownership);

                _crosspoints[key] = updated;

                if (previous is null ||
                    previous.SourceIndex != updated.SourceIndex ||
                    previous.IsLocked != updated.IsLocked ||
                    previous.LockOwnership != updated.LockOwnership)
                {
                    events.Add(new CrosspointChangedEvent(_device.Id, updated, now, previous));
                }
            }
        }

        return events;
    }

    private (List<CrosspointChangedEvent> CrosspointEvents, List<ParameterChangedEvent> ParamEvents, RouterConfigurationChangedEvent? ConfigEvent) ApplyLocks(VideohubLocksMessage locks)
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
        var paramEvents = new List<ParameterChangedEvent>();
        RouterConfigurationChangedEvent? configEvent = null;

        lock (_stateLock)
        {
            var lockDict = GetLockDictionaryUnlocked(level);
            var configChanged = false;

            foreach (var (index, state) in locks.Locks)
            {
                var ownership = MapOwnership(state);
                var isLocked = ownership != RouterLockOwnership.Unlocked;

                if (!lockDict.TryGetValue(index, out var prevOwnership) || prevOwnership != ownership)
                {
                    lockDict[index] = ownership;
                    configChanged = true;
                }

                var portKey = new PortKey(RouterPortDirection.Output, level, index);
                if (_ports.TryGetValue(portKey, out var existingPort))
                {
                    _ports[portKey] = existingPort with { IsLocked = isLocked, LockOwnership = ownership };
                }

                var xptKey = new CrosspointKey(level, index);
                if (_crosspoints.TryGetValue(xptKey, out var existingXpt) &&
                    (existingXpt.IsLocked != isLocked || existingXpt.LockOwnership != ownership))
                {
                    var updated = existingXpt with { IsLocked = isLocked, LockOwnership = ownership, UpdatedAt = now };
                    _crosspoints[xptKey] = updated;
                    events.Add(new CrosspointChangedEvent(_device.Id, updated, now, existingXpt));
                }
            }

            if (configChanged)
            {
                AddParameterIfChanged(paramEvents, "locked_outputs", "Locked Outputs", CountLockedOutputsUnlocked(), null, now);
                _lastConfigUpdatedAt = now;
                configEvent = new RouterConfigurationChangedEvent(_device.Id, BuildConfigurationSnapshotUnlocked(), now);
            }
        }

        return (events, paramEvents, configEvent);
    }

    private RouterConfigurationSnapshot BuildConfigurationSnapshotUnlocked() =>
        new(
            DeviceId: _device.Id,
            ModelName: _modelName,
            FriendlyName: _friendlyName,
            ProtocolVersion: _protocolVersion,
            TakeMode: _takeMode,
            OutputTakeModes: new Dictionary<int, bool>(_outputTakeModes),
            VideoInputStatuses: new Dictionary<int, PortHardwareStatus>(_videoInputStatuses),
            VideoOutputStatuses: new Dictionary<int, PortHardwareStatus>(_videoOutputStatuses),
            SerialPortDirections: new Dictionary<int, SerialPortDirection>(_serialPortDirections),
            VideoOutputLocks: new Dictionary<int, RouterLockOwnership>(_videoOutputLocks),
            MonitoringOutputLocks: new Dictionary<int, RouterLockOwnership>(_monitoringOutputLocks),
            SerialPortLocks: new Dictionary<int, RouterLockOwnership>(_serialPortLocks),
            InitialDumpCompleted: _initialDumpCompleted,
            UpdatedAt: _lastConfigUpdatedAt == default ? _timeProvider.GetUtcNow() : _lastConfigUpdatedAt);

    private IReadOnlyList<RouterPort> BuildPortsSnapshotUnlocked() =>
        _ports.Values
            .OrderBy(p => p.Direction)
            .ThenBy(p => p.Level, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.Index)
            .ToArray();

    private Dictionary<int, RouterLockOwnership> GetLockDictionaryUnlocked(string level) => level switch
    {
        VideoLevel => _videoOutputLocks,
        MonitoringLevel => _monitoringOutputLocks,
        SerialLevel => _serialPortLocks,
        _ => throw new ArgumentOutOfRangeException(nameof(level), level, null)
    };

    private int CountLockedOutputsUnlocked() =>
        _videoOutputLocks.Values.Count(o => o != RouterLockOwnership.Unlocked) +
        _monitoringOutputLocks.Values.Count(o => o != RouterLockOwnership.Unlocked) +
        _serialPortLocks.Values.Count(o => o != RouterLockOwnership.Unlocked);

    private static RouterLockOwnership MapOwnership(VideohubLockState state) => state switch
    {
        VideohubLockState.Owned => RouterLockOwnership.Owned,
        VideohubLockState.Locked => RouterLockOwnership.LockedByOther,
        VideohubLockState.Unlocked or VideohubLockState.ForceUnlock => RouterLockOwnership.Unlocked,
        _ => RouterLockOwnership.Unlocked
    };

    private static PortHardwareStatus ParsePortHardwareStatus(string value)
    {
        if (string.Equals(value, "BNC", StringComparison.OrdinalIgnoreCase))
        {
            return PortHardwareStatus.Bnc;
        }
        if (string.Equals(value, "Optical", StringComparison.OrdinalIgnoreCase))
        {
            return PortHardwareStatus.Optical;
        }
        if (string.Equals(value, "None", StringComparison.OrdinalIgnoreCase))
        {
            return PortHardwareStatus.None;
        }

        return PortHardwareStatus.Unknown;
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
