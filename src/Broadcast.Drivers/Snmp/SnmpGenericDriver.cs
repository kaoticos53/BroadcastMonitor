using System.Globalization;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Core;
using Broadcast.Protocols.Snmp;

namespace Broadcast.Drivers.Snmp;

public sealed class SnmpGenericDriver : IDeviceDriver, ITelemetryProvider, IAlarmSource, ISnmpTrapHandler
{
    private readonly ISnmpTransport _transport;
    private readonly SnmpProfile _profile;
    private readonly IEventBus _eventBus;
    private readonly IPollingScheduler? _pollingScheduler;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _pollInterval;
    private readonly string _pollJobId;

    private readonly object _stateLock = new();
    private readonly Dictionary<string, Parameter> _lastParameters = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Alarm> _activeAlarms = new(StringComparer.Ordinal);

    private Device _device;
    private ConnectionState _lastConnectionState;
    private int _disposed;

    public SnmpGenericDriver(
        Device device,
        ISnmpTransport transport,
        SnmpProfile profile,
        IEventBus eventBus,
        IPollingScheduler? pollingScheduler = null,
        TimeProvider? timeProvider = null,
        TimeSpan? pollIntervalOverride = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(eventBus);

        if (pollIntervalOverride is { TotalMilliseconds: <= 0 })
        {
            throw new ArgumentOutOfRangeException(nameof(pollIntervalOverride), "pollIntervalOverride must be greater than zero.");
        }

        _device = device;
        _transport = transport;
        _profile = profile;
        _eventBus = eventBus;
        _pollingScheduler = pollingScheduler;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _pollInterval = pollIntervalOverride ?? profile.EffectivePollInterval;
        _pollJobId = $"snmp:{device.Id}";
        _lastConnectionState = transport.State;

        _transport.StateChanged += OnTransportStateChanged;
    }

    public static SnmpGenericDriver FromJson(
        Device device,
        ISnmpTransport transport,
        string profileJson,
        IEventBus eventBus,
        IPollingScheduler? pollingScheduler = null,
        TimeProvider? timeProvider = null,
        TimeSpan? pollIntervalOverride = null)
    {
        var profile = SnmpProfileParser.Parse(profileJson);
        return new SnmpGenericDriver(device, transport, profile, eventBus, pollingScheduler, timeProvider, pollIntervalOverride);
    }

    public static SnmpGenericDriver FromProfileFile(
        Device device,
        ISnmpTransport transport,
        string profileFilePath,
        IEventBus eventBus,
        IPollingScheduler? pollingScheduler = null,
        TimeProvider? timeProvider = null,
        TimeSpan? pollIntervalOverride = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(profileFilePath);
        var json = File.ReadAllText(profileFilePath);
        return FromJson(device, transport, json, eventBus, pollingScheduler, timeProvider, pollIntervalOverride);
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

    public SnmpProfile Profile => _profile;

    public ConnectionState ConnectionState => _transport.State;

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);

        await _transport.ConnectAsync(cancellationToken).ConfigureAwait(false);

        if (_pollingScheduler is not null && !_pollingScheduler.ActiveJobs.Contains(_pollJobId))
        {
            _pollingScheduler.StartJob(
                jobId: _pollJobId,
                interval: _pollInterval,
                callback: ct => PollParametersAsync(ct),
                runImmediately: true,
                cancellationToken: cancellationToken);
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        if (_pollingScheduler is not null)
        {
            await _pollingScheduler.StopJobAsync(_pollJobId).ConfigureAwait(false);
        }

        await _transport.DisconnectAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<Parameter>> PollParametersAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);

        var oidValues = new Dictionary<string, object?>(StringComparer.Ordinal);

        var getOids = _profile.EffectiveMetrics
            .Where(m => m.Mode == SnmpQueryMode.Get)
            .Select(m => m.Oid)
            .Concat(_profile.EffectiveParameters.Select(p => p.Oid))
            .Concat(_profile.EffectiveAlarms.Select(a => a.Oid))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (getOids.Length > 0)
        {
            var variables = await _transport.GetAsync(getOids, cancellationToken).ConfigureAwait(false);
            foreach (var variable in variables)
            {
                oidValues[variable.Oid] = variable.Value;
            }
        }

        var walkRoots = _profile.EffectiveMetrics
            .Where(m => m.Mode == SnmpQueryMode.Walk)
            .Select(m => m.Oid)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        foreach (var rootOid in walkRoots)
        {
            var walked = await _transport.WalkAsync(rootOid, cancellationToken).ConfigureAwait(false);
            foreach (var variable in walked)
            {
                oidValues[variable.Oid] = variable.Value;
            }
        }

        var now = _timeProvider.GetUtcNow();
        var deviceId = Device.Id;
        var mapping = SnmpProfileMapper.Map(_profile, deviceId, oidValues, now);

        var parameterEvents = new List<ParameterChangedEvent>();
        var raisedEvents = new List<AlarmRaisedEvent>();
        var clearedEvents = new List<AlarmClearedEvent>();

        lock (_stateLock)
        {
            foreach (var parameter in mapping.Parameters)
            {
                _lastParameters.TryGetValue(parameter.Id, out var previous);
                _lastParameters[parameter.Id] = parameter;

                if (previous is null || !Equals(previous.Value, parameter.Value) || previous.IsValid != parameter.IsValid)
                {
                    parameterEvents.Add(new ParameterChangedEvent(deviceId, parameter, now, previous));
                }
            }

            var currentTriggeredIds = new HashSet<string>(mapping.ActiveAlarms.Select(a => a.Id), StringComparer.Ordinal);

            foreach (var triggered in mapping.ActiveAlarms)
            {
                if (!_activeAlarms.ContainsKey(triggered.Id))
                {
                    _activeAlarms[triggered.Id] = triggered;
                    raisedEvents.Add(new AlarmRaisedEvent(deviceId, triggered, now));
                }
            }

            var clearedIds = _activeAlarms.Keys
                .Where(id => !id.Contains(":trap:", StringComparison.Ordinal) && !currentTriggeredIds.Contains(id))
                .ToArray();

            foreach (var clearedId in clearedIds)
            {
                var existing = _activeAlarms[clearedId];
                _activeAlarms.Remove(clearedId);
                var cleared = existing.Clear(now);
                clearedEvents.Add(new AlarmClearedEvent(deviceId, cleared, now));
            }
        }

        foreach (var evt in parameterEvents)
        {
            await _eventBus.PublishAsync(evt, cancellationToken).ConfigureAwait(false);
        }

        foreach (var evt in raisedEvents)
        {
            await _eventBus.PublishAsync(evt, cancellationToken).ConfigureAwait(false);
        }

        foreach (var evt in clearedEvents)
        {
            await _eventBus.PublishAsync(evt, cancellationToken).ConfigureAwait(false);
        }

        return mapping.Parameters;
    }

    public async Task<bool> TryHandleTrapAsync(RawSnmpTrapMessage trap, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(trap);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);

        var deviceId = Device.Id;
        var result = SnmpTrapMapper.Map(_profile, deviceId, trap.TrapOid, trap.Variables, trap.ReceivedAt);
        if (!result.Matched)
        {
            return false;
        }

        var parameterEvents = new List<ParameterChangedEvent>(result.Parameters.Count);
        AlarmRaisedEvent? raisedEvent = null;
        AlarmClearedEvent? clearedEvent = null;

        lock (_stateLock)
        {
            foreach (var parameter in result.Parameters)
            {
                _lastParameters.TryGetValue(parameter.Id, out var previous);
                _lastParameters[parameter.Id] = parameter;
                if (previous is null || !Equals(previous.Value, parameter.Value) || previous.IsValid != parameter.IsValid)
                {
                    parameterEvents.Add(new ParameterChangedEvent(deviceId, parameter, trap.ReceivedAt, previous));
                }
            }

            if (result.RaisedAlarm is not null && !_activeAlarms.ContainsKey(result.RaisedAlarm.Id))
            {
                _activeAlarms[result.RaisedAlarm.Id] = result.RaisedAlarm;
                raisedEvent = new AlarmRaisedEvent(deviceId, result.RaisedAlarm, trap.ReceivedAt);
            }

            if (result.ClearedAlarmId is not null && _activeAlarms.TryGetValue(result.ClearedAlarmId, out var existing))
            {
                _activeAlarms.Remove(result.ClearedAlarmId);
                var cleared = existing.Clear(trap.ReceivedAt);
                clearedEvent = new AlarmClearedEvent(deviceId, cleared, trap.ReceivedAt);
            }
        }

        foreach (var evt in parameterEvents)
        {
            await _eventBus.PublishAsync(evt, cancellationToken).ConfigureAwait(false);
        }

        if (raisedEvent is not null)
        {
            await _eventBus.PublishAsync(raisedEvent, cancellationToken).ConfigureAwait(false);
        }

        if (clearedEvent is not null)
        {
            await _eventBus.PublishAsync(clearedEvent, cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    public Task<IReadOnlyList<Alarm>> GetActiveAlarmsAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_stateLock)
        {
            IReadOnlyList<Alarm> snapshot = _activeAlarms.Values
                .OrderByDescending(a => a.RaisedAt)
                .ToArray();
            return Task.FromResult(snapshot);
        }
    }

    public Task<Alarm> AcknowledgeAlarmAsync(
        string alarmId,
        string? acknowledgedBy = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(alarmId);

        lock (_stateLock)
        {
            if (!_activeAlarms.TryGetValue(alarmId, out var existing))
            {
                throw new KeyNotFoundException($"Active alarm '{alarmId}' was not found on device '{_device.Id}'.");
            }

            var acked = existing.Acknowledge(acknowledgedBy, _timeProvider.GetUtcNow());
            _activeAlarms[alarmId] = acked;
            return Task.FromResult(acked);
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
                case "poll":
                    var parameters = await PollParametersAsync(cancellationToken).ConfigureAwait(false);
                    return new CommandResult(command.Id, true, $"Polled {parameters.Count} parameters.", _timeProvider.GetUtcNow());

                case "acknowledge_alarm":
                {
                    if (command.Arguments is null || !command.Arguments.TryGetValue("alarmId", out var rawId) || rawId is null)
                    {
                        return new CommandResult(command.Id, false, "Missing required argument 'alarmId'.", _timeProvider.GetUtcNow());
                    }

                    var alarmId = Convert.ToString(rawId, CultureInfo.InvariantCulture) ?? string.Empty;
                    string? acknowledgedBy = null;
                    if (command.Arguments.TryGetValue("acknowledgedBy", out var rawUser) && rawUser is not null)
                    {
                        acknowledgedBy = Convert.ToString(rawUser, CultureInfo.InvariantCulture);
                    }

                    await AcknowledgeAlarmAsync(alarmId, acknowledgedBy, cancellationToken).ConfigureAwait(false);
                    return new CommandResult(command.Id, true, $"Alarm '{alarmId}' acknowledged.", _timeProvider.GetUtcNow());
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
}
