using System.Globalization;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Core;

namespace Broadcast.Drivers.Simulation;

public sealed record SimulatedVideohubOptions
{
    public string ModelName { get; init; } = "Blackmagic Smart Videohub";
    public string ProtocolVersion { get; init; } = "2.8";
    public IReadOnlyList<string> InputLabels { get; init; } = [];
    public IReadOnlyList<string> OutputLabels { get; init; } = [];
    public IReadOnlyList<string> MonitoringOutputLabels { get; init; } = [];
    public IReadOnlyList<string> SerialPortLabels { get; init; } = [];
    public IReadOnlyDictionary<int, PortHardwareStatus>? VideoInputStatuses { get; init; }
    public IReadOnlyDictionary<int, PortHardwareStatus>? VideoOutputStatuses { get; init; }
    public IReadOnlyDictionary<int, SerialPortDirection>? SerialPortDirections { get; init; }
    public IReadOnlyCollection<int>? LockedOutputs { get; init; }
    public bool TakeMode { get; init; }
}

public sealed class SimulatedVideohubDriver :
    IDeviceDriver,
    IRouterControl,
    IRouterLockControl,
    IRouterConfigurationControl,
    ITelemetryProvider
{
    private const string VideoLevel = "Video";
    private const string MonitoringLevel = "Monitoring";
    private const string SerialLevel = "Serial";

    private readonly IEventBus _eventBus;
    private readonly TimeProvider _timeProvider;
    private readonly string _modelName;
    private readonly string _protocolVersion;
    private readonly int _videoInputs;
    private readonly int _videoOutputs;
    private readonly int _monitoringOutputs;
    private readonly int _serialPorts;

    private readonly object _stateLock = new();
    private readonly Dictionary<(RouterPortDirection Dir, string Level, int Index), RouterPort> _ports = new();
    private readonly Dictionary<(string Level, int Dest), Crosspoint> _crosspoints = new();
    private readonly Dictionary<int, PortHardwareStatus> _videoInputStatuses = new();
    private readonly Dictionary<int, PortHardwareStatus> _videoOutputStatuses = new();
    private readonly Dictionary<int, SerialPortDirection> _serialDirections = new();
    private readonly Dictionary<int, RouterLockOwnership> _videoLocks = new();
    private readonly Dictionary<int, RouterLockOwnership> _monitoringLocks = new();
    private readonly Dictionary<int, RouterLockOwnership> _serialLocks = new();
    private readonly Dictionary<int, bool> _outputTakeModes = new();

    private Device _device;
    private ConnectionState _connectionState = ConnectionState.Disconnected;
    private bool _takeMode;
    private DateTimeOffset _updatedAt;
    private int _disposed;

    public SimulatedVideohubDriver(
        Device device,
        IEventBus eventBus,
        SimulatedVideohubOptions options,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(eventBus);
        ArgumentNullException.ThrowIfNull(options);

        _device = device;
        _eventBus = eventBus;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _modelName = string.IsNullOrWhiteSpace(options.ModelName) ? device.Name : options.ModelName;
        _protocolVersion = string.IsNullOrWhiteSpace(options.ProtocolVersion) ? "2.8" : options.ProtocolVersion;
        _takeMode = options.TakeMode;
        _updatedAt = _timeProvider.GetUtcNow();

        _videoInputs = Math.Max(1, options.InputLabels.Count);
        _videoOutputs = Math.Max(1, options.OutputLabels.Count);
        _monitoringOutputs = options.MonitoringOutputLabels.Count;
        _serialPorts = options.SerialPortLabels.Count;

        var lockedSet = options.LockedOutputs is not null
            ? new HashSet<int>(options.LockedOutputs)
            : [];

        for (var i = 0; i < _videoInputs; i++)
        {
            var label = i < options.InputLabels.Count ? options.InputLabels[i] : $"SDI IN {i + 1}";
            var status = options.VideoInputStatuses is not null && options.VideoInputStatuses.TryGetValue(i, out var s)
                ? s
                : PortHardwareStatus.Bnc;
            _videoInputStatuses[i] = status;
            _ports[(RouterPortDirection.Input, VideoLevel, i)] =
                new RouterPort(i, label, RouterPortDirection.Input, VideoLevel, IsLocked: false, LockOwnership: RouterLockOwnership.Unlocked);
        }

        for (var i = 0; i < _videoOutputs; i++)
        {
            var label = i < options.OutputLabels.Count ? options.OutputLabels[i] : $"SDI OUT {i + 1}";
            var status = options.VideoOutputStatuses is not null && options.VideoOutputStatuses.TryGetValue(i, out var s)
                ? s
                : PortHardwareStatus.Bnc;
            var ownership = lockedSet.Contains(i) ? RouterLockOwnership.LockedByOther : RouterLockOwnership.Unlocked;
            var isLocked = ownership != RouterLockOwnership.Unlocked;
            _videoOutputStatuses[i] = status;
            _videoLocks[i] = ownership;
            _ports[(RouterPortDirection.Output, VideoLevel, i)] =
                new RouterPort(i, label, RouterPortDirection.Output, VideoLevel, isLocked, ownership);
            _crosspoints[(VideoLevel, i)] =
                new Crosspoint(_device.Id, i, i % _videoInputs, VideoLevel, isLocked, _updatedAt, ownership);
        }

        for (var i = 0; i < _monitoringOutputs; i++)
        {
            var label = options.MonitoringOutputLabels[i];
            _monitoringLocks[i] = RouterLockOwnership.Unlocked;
            _ports[(RouterPortDirection.Output, MonitoringLevel, i)] =
                new RouterPort(i, label, RouterPortDirection.Output, MonitoringLevel, false, RouterLockOwnership.Unlocked);
            _crosspoints[(MonitoringLevel, i)] =
                new Crosspoint(_device.Id, i, i % _videoInputs, MonitoringLevel, false, _updatedAt, RouterLockOwnership.Unlocked);
        }

        for (var i = 0; i < _serialPorts; i++)
        {
            var label = options.SerialPortLabels[i];
            var dir = options.SerialPortDirections is not null && options.SerialPortDirections.TryGetValue(i, out var d)
                ? d
                : SerialPortDirection.Auto;
            _serialDirections[i] = dir;
            _serialLocks[i] = RouterLockOwnership.Unlocked;
            _ports[(RouterPortDirection.Output, SerialLevel, i)] =
                new RouterPort(i, label, RouterPortDirection.Output, SerialLevel, false, RouterLockOwnership.Unlocked);
            _crosspoints[(SerialLevel, i)] =
                new Crosspoint(_device.Id, i, i, SerialLevel, false, _updatedAt, RouterLockOwnership.Unlocked);
        }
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

    public ConnectionState ConnectionState
    {
        get
        {
            lock (_stateLock)
            {
                return _connectionState;
            }
        }
    }

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        await TransitionStateAsync(ConnectionState.Connecting, cancellationToken).ConfigureAwait(false);
        await TransitionStateAsync(ConnectionState.Connected, cancellationToken).ConfigureAwait(false);

        RouterPort[] ports;
        Crosspoint[] crosspoints;
        RouterConfigurationSnapshot config;
        Parameter[] parameters;
        var now = _timeProvider.GetUtcNow();

        lock (_stateLock)
        {
            ports = GetOrderedPortsUnlocked();
            crosspoints = GetOrderedCrosspointsUnlocked();
            config = BuildConfigurationSnapshotUnlocked();
            parameters = BuildParametersUnlocked(now);
        }

        await _eventBus.PublishAsync(new RouterInventoryChangedEvent(_device.Id, ports, now), cancellationToken).ConfigureAwait(false);
        await _eventBus.PublishAsync(new RouterConfigurationChangedEvent(_device.Id, config, now), cancellationToken).ConfigureAwait(false);
        foreach (var cp in crosspoints)
        {
            await _eventBus.PublishAsync(new CrosspointChangedEvent(_device.Id, cp, now), cancellationToken).ConfigureAwait(false);
        }
        foreach (var p in parameters)
        {
            await _eventBus.PublishAsync(new ParameterChangedEvent(_device.Id, p, now), cancellationToken).ConfigureAwait(false);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken = default) =>
        TransitionStateAsync(ConnectionState.Disconnected, cancellationToken);

    public Task<IReadOnlyList<RouterPort>> GetPortsAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_stateLock)
        {
            return Task.FromResult<IReadOnlyList<RouterPort>>(GetOrderedPortsUnlocked());
        }
    }

    public Task<IReadOnlyList<Crosspoint>> GetCrosspointsAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_stateLock)
        {
            return Task.FromResult<IReadOnlyList<Crosspoint>>(GetOrderedCrosspointsUnlocked());
        }
    }

    public async Task<Crosspoint> RouteAsync(
        int destinationIndex,
        int sourceIndex,
        string level = VideoLevel,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        cancellationToken.ThrowIfCancellationRequested();

        var normalizedLevel = NormalizeLevel(level);
        var (maxSrc, maxDest) = GetLevelBounds(normalizedLevel);
        if (destinationIndex < 0 || destinationIndex >= maxDest)
        {
            throw new ArgumentOutOfRangeException(nameof(destinationIndex), destinationIndex, $"Destination index out of range for {normalizedLevel} (0..{maxDest - 1}).");
        }
        if (sourceIndex < 0 || sourceIndex >= maxSrc)
        {
            throw new ArgumentOutOfRangeException(nameof(sourceIndex), sourceIndex, $"Source index out of range for {normalizedLevel} (0..{maxSrc - 1}).");
        }

        Crosspoint previous;
        Crosspoint updated;
        var now = _timeProvider.GetUtcNow();

        lock (_stateLock)
        {
            var key = (normalizedLevel, destinationIndex);
            previous = _crosspoints[key];
            if (previous.IsLocked)
            {
                throw new InvalidOperationException($"Destination {destinationIndex} on level '{normalizedLevel}' is locked.");
            }

            updated = previous with { SourceIndex = sourceIndex, UpdatedAt = now };
            _crosspoints[key] = updated;
        }

        await _eventBus.PublishAsync(new CrosspointChangedEvent(_device.Id, updated, now, previous), cancellationToken).ConfigureAwait(false);
        return updated;
    }

    public async Task<Crosspoint> SetOutputLockAsync(
        int destinationIndex,
        bool isLocked,
        string level = VideoLevel,
        bool forceUnlock = false,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        cancellationToken.ThrowIfCancellationRequested();

        var normalizedLevel = NormalizeLevel(level);
        var (_, maxDest) = GetLevelBounds(normalizedLevel);
        if (destinationIndex < 0 || destinationIndex >= maxDest)
        {
            throw new ArgumentOutOfRangeException(nameof(destinationIndex), destinationIndex, $"Destination index out of range for {normalizedLevel} (0..{maxDest - 1}).");
        }

        Crosspoint previous;
        Crosspoint updated;
        RouterConfigurationSnapshot config;
        var now = _timeProvider.GetUtcNow();

        lock (_stateLock)
        {
            var lockMap = GetLockMapUnlocked(normalizedLevel);
            var currentOwnership = lockMap.GetValueOrDefault(destinationIndex, RouterLockOwnership.Unlocked);
            if (!isLocked && currentOwnership == RouterLockOwnership.LockedByOther && !forceUnlock)
            {
                throw new InvalidOperationException($"Destination {destinationIndex} is locked by another client. Use forceUnlock.");
            }

            var nextOwnership = isLocked ? RouterLockOwnership.Owned : RouterLockOwnership.Unlocked;
            lockMap[destinationIndex] = nextOwnership;

            var cpKey = (normalizedLevel, destinationIndex);
            previous = _crosspoints[cpKey];
            updated = previous with { IsLocked = isLocked, LockOwnership = nextOwnership, UpdatedAt = now };
            _crosspoints[cpKey] = updated;

            var portKey = (RouterPortDirection.Output, normalizedLevel, destinationIndex);
            if (_ports.TryGetValue(portKey, out var existingPort))
            {
                _ports[portKey] = existingPort with { IsLocked = isLocked, LockOwnership = nextOwnership };
            }

            _updatedAt = now;
            config = BuildConfigurationSnapshotUnlocked();
        }

        await _eventBus.PublishAsync(new CrosspointChangedEvent(_device.Id, updated, now, previous), cancellationToken).ConfigureAwait(false);
        await _eventBus.PublishAsync(new RouterConfigurationChangedEvent(_device.Id, config, now), cancellationToken).ConfigureAwait(false);
        return updated;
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
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        if (label.Contains('\r') || label.Contains('\n'))
        {
            throw new ArgumentException("Port label cannot contain newline characters.", nameof(label));
        }

        var normalizedLevel = NormalizeLevel(level);
        RouterPort[] portsSnapshot;
        var now = _timeProvider.GetUtcNow();

        lock (_stateLock)
        {
            var key = (direction, normalizedLevel, index);
            if (!_ports.TryGetValue(key, out var existing))
            {
                throw new ArgumentOutOfRangeException(nameof(index), index, $"Port {direction} {normalizedLevel} {index} does not exist.");
            }

            _ports[key] = existing with { Label = label.Trim() };
            _updatedAt = now;
            portsSnapshot = GetOrderedPortsUnlocked();
        }

        await _eventBus.PublishAsync(new RouterInventoryChangedEvent(_device.Id, portsSnapshot, now), cancellationToken).ConfigureAwait(false);
    }

    public async Task<RouterConfigurationSnapshot> SetTakeModeAsync(
        bool enabled,
        int? outputIndex = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        var now = _timeProvider.GetUtcNow();
        RouterConfigurationSnapshot snapshot;
        Parameter param;

        lock (_stateLock)
        {
            if (outputIndex.HasValue)
            {
                if (outputIndex.Value < 0 || outputIndex.Value >= _videoOutputs)
                {
                    throw new ArgumentOutOfRangeException(nameof(outputIndex), outputIndex.Value, $"Output index must be less than {_videoOutputs}.");
                }

                _outputTakeModes[outputIndex.Value] = enabled;
            }
            else
            {
                _takeMode = enabled;
            }

            _updatedAt = now;
            snapshot = BuildConfigurationSnapshotUnlocked();
            param = new Parameter(_device.Id, "take_mode", "Take Mode", _takeMode, now, null, IsValid: true);
        }

        await _eventBus.PublishAsync(new RouterConfigurationChangedEvent(_device.Id, snapshot, now), cancellationToken).ConfigureAwait(false);
        await _eventBus.PublishAsync(new ParameterChangedEvent(_device.Id, param, now), cancellationToken).ConfigureAwait(false);
        return snapshot;
    }

    public async Task<RouterConfigurationSnapshot> SetSerialPortDirectionAsync(
        int portIndex,
        SerialPortDirection direction,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        if (portIndex < 0 || portIndex >= _serialPorts)
        {
            throw new ArgumentOutOfRangeException(nameof(portIndex), portIndex, $"Serial port index out of range (0..{_serialPorts - 1}).");
        }

        var now = _timeProvider.GetUtcNow();
        RouterConfigurationSnapshot snapshot;
        lock (_stateLock)
        {
            _serialDirections[portIndex] = direction;
            _updatedAt = now;
            snapshot = BuildConfigurationSnapshotUnlocked();
        }

        await _eventBus.PublishAsync(new RouterConfigurationChangedEvent(_device.Id, snapshot, now), cancellationToken).ConfigureAwait(false);
        return snapshot;
    }

    public Task<IReadOnlyList<Parameter>> PollParametersAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var now = _timeProvider.GetUtcNow();
        lock (_stateLock)
        {
            return Task.FromResult<IReadOnlyList<Parameter>>(BuildParametersUnlocked(now));
        }
    }

    public async Task<CommandResult> ExecuteCommandAsync(Command command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var action = command.Action.Trim().ToLowerInvariant();
        try
        {
            switch (action)
            {
                case "route":
                {
                    var dest = GetRequiredIntArg(command, "destination");
                    var src = GetRequiredIntArg(command, "source");
                    var level = command.Arguments is not null && command.Arguments.TryGetValue("level", out var lv) ? lv?.ToString() ?? VideoLevel : VideoLevel;
                    await RouteAsync(dest, src, level, cancellationToken).ConfigureAwait(false);
                    return new CommandResult(command.Id, true, $"Routed {level} {dest} <- {src}.", _timeProvider.GetUtcNow());
                }
                case "lock":
                case "unlock":
                {
                    var dest = GetRequiredIntArg(command, "destination");
                    var level = command.Arguments is not null && command.Arguments.TryGetValue("level", out var lv) ? lv?.ToString() ?? VideoLevel : VideoLevel;
                    await SetOutputLockAsync(dest, action == "lock", level, cancellationToken: cancellationToken).ConfigureAwait(false);
                    return new CommandResult(command.Id, true, $"Updated lock on {level} {dest}.", _timeProvider.GetUtcNow());
                }
                default:
                    return new CommandResult(command.Id, false, $"Unsupported action '{command.Action}'.", _timeProvider.GetUtcNow());
            }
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

        await StopAsync(CancellationToken.None).ConfigureAwait(false);
    }

    private (int MaxSrc, int MaxDest) GetLevelBounds(string normalizedLevel) =>
        normalizedLevel switch
        {
            VideoLevel => (_videoInputs, _videoOutputs),
            MonitoringLevel => (_videoInputs, _monitoringOutputs),
            SerialLevel => (_serialPorts, _serialPorts),
            _ => throw new ArgumentOutOfRangeException(nameof(normalizedLevel), normalizedLevel, "Unsupported Videohub level.")
        };

    private Dictionary<int, RouterLockOwnership> GetLockMapUnlocked(string normalizedLevel) =>
        normalizedLevel switch
        {
            VideoLevel => _videoLocks,
            MonitoringLevel => _monitoringLocks,
            SerialLevel => _serialLocks,
            _ => throw new ArgumentOutOfRangeException(nameof(normalizedLevel), normalizedLevel, "Unsupported Videohub level.")
        };

    private static string NormalizeLevel(string? level) =>
        level?.Trim().ToLowerInvariant() switch
        {
            null or "" or "video" => VideoLevel,
            "monitoring" => MonitoringLevel,
            "serial" => SerialLevel,
            _ => throw new ArgumentOutOfRangeException(nameof(level), level, "Unsupported Videohub level.")
        };

    private RouterPort[] GetOrderedPortsUnlocked() =>
        _ports.Values
            .OrderBy(p => p.Direction)
            .ThenBy(p => p.Level, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.Index)
            .ToArray();

    private Crosspoint[] GetOrderedCrosspointsUnlocked() =>
        _crosspoints.Values
            .OrderBy(c => c.Level, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.DestinationIndex)
            .ToArray();

    private RouterConfigurationSnapshot BuildConfigurationSnapshotUnlocked() =>
        new(
            DeviceId: _device.Id,
            ModelName: _modelName,
            FriendlyName: _device.Name,
            ProtocolVersion: _protocolVersion,
            TakeMode: _takeMode,
            OutputTakeModes: new Dictionary<int, bool>(_outputTakeModes),
            VideoInputStatuses: new Dictionary<int, PortHardwareStatus>(_videoInputStatuses),
            VideoOutputStatuses: new Dictionary<int, PortHardwareStatus>(_videoOutputStatuses),
            SerialPortDirections: new Dictionary<int, SerialPortDirection>(_serialDirections),
            VideoOutputLocks: new Dictionary<int, RouterLockOwnership>(_videoLocks),
            MonitoringOutputLocks: new Dictionary<int, RouterLockOwnership>(_monitoringLocks),
            SerialPortLocks: new Dictionary<int, RouterLockOwnership>(_serialLocks),
            InitialDumpCompleted: true,
            UpdatedAt: _updatedAt);

    private Parameter[] BuildParametersUnlocked(DateTimeOffset now)
    {
        var lockedCount = _videoLocks.Values.Count(v => v != RouterLockOwnership.Unlocked)
            + _monitoringLocks.Values.Count(v => v != RouterLockOwnership.Unlocked)
            + _serialLocks.Values.Count(v => v != RouterLockOwnership.Unlocked);

        return
        [
            new Parameter(_device.Id, "model_name", "Model Name", _modelName, now, null, IsValid: true, Category: "Hardware"),
            new Parameter(_device.Id, "protocol_version", "Protocol Version", _protocolVersion, now, null, IsValid: true, Category: "Hardware"),
            new Parameter(_device.Id, "take_mode", "Take Mode", _takeMode, now, null, IsValid: true, Category: "Hardware"),
            new Parameter(_device.Id, "locked_outputs", "Locked Outputs", lockedCount, now, null, IsValid: true, Category: "Hardware")
        ];
    }

    private async Task TransitionStateAsync(ConnectionState newState, CancellationToken cancellationToken)
    {
        ConnectionState previous;
        string deviceId;
        lock (_stateLock)
        {
            previous = _connectionState;
            if (previous == newState) return;
            _connectionState = newState;
            _device = _device with { ConnectionState = newState };
            deviceId = _device.Id;
        }

        await _eventBus.PublishAsync(
                new ConnectionStateChangedEvent(deviceId, previous, newState, _timeProvider.GetUtcNow()),
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static int GetRequiredIntArg(Command command, string name)
    {
        if (command.Arguments is null || !command.Arguments.TryGetValue(name, out var raw) || raw is null)
        {
            throw new ArgumentException($"Command '{command.Action}' requires integer argument '{name}'.");
        }

        return Convert.ToInt32(raw, CultureInfo.InvariantCulture);
    }
}
