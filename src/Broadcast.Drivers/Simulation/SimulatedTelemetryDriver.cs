using System.Globalization;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Core;

namespace Broadcast.Drivers.Simulation;

public sealed class SimulatedTelemetryDriver : IDeviceDriver, ITelemetryProvider, IAlarmSource
{
    private const double HighTempThresholdC = 75.0;
    private const string TempAlarmSuffix = "temp_high";

    private readonly IEventBus _eventBus;
    private readonly IPollingScheduler? _pollingScheduler;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _pollInterval;
    private readonly string _pollJobId;

    private readonly object _stateLock = new();
    private readonly Dictionary<string, Parameter> _lastParameters = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Alarm> _activeAlarms = new(StringComparer.Ordinal);

    private Device _device;
    private ConnectionState _connectionState = ConnectionState.Disconnected;
    private int _tick;
    private int _disposed;

    public SimulatedTelemetryDriver(
        Device device,
        IEventBus eventBus,
        IPollingScheduler? pollingScheduler = null,
        TimeProvider? timeProvider = null,
        TimeSpan? pollInterval = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(eventBus);

        _device = device;
        _eventBus = eventBus;
        _pollingScheduler = pollingScheduler;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _pollInterval = pollInterval ?? TimeSpan.FromSeconds(3);
        _pollJobId = $"sim-telemetry:{device.Id}";

        if (_pollInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(pollInterval), "pollInterval must be greater than zero.");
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

        await TransitionStateAsync(ConnectionState.Disconnected, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<Parameter>> PollParametersAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        cancellationToken.ThrowIfCancellationRequested();

        var step = Interlocked.Increment(ref _tick) - 1;
        // Oscillates realistically between 58 °C and 82 °C to demonstrate raised and cleared alarms.
        var cpuTemp = Math.Round(70.0 + 12.0 * Math.Sin(step * 0.65), 1);
        var psuVoltage = Math.Round(12.1 + 0.1 * Math.Cos(step * 0.4), 2);
        var signalStatus = "1080i50 Locked";

        var now = _timeProvider.GetUtcNow();
        var deviceId = Device.Id;
        var alarmId = $"{deviceId}:{TempAlarmSuffix}";

        var parameters = new[]
        {
            new Parameter(deviceId, "cpu_temp", "CPU Temperature", cpuTemp, now, "°C", IsValid: true),
            new Parameter(deviceId, "psu_voltage", "PSU 1 Voltage", psuVoltage, now, "V", IsValid: true),
            new Parameter(deviceId, "sdi_signal", "SDI Reference", signalStatus, now, Unit: null, IsValid: true)
        };

        var parameterEvents = new List<ParameterChangedEvent>(parameters.Length);
        AlarmRaisedEvent? raisedEvent = null;
        AlarmClearedEvent? clearedEvent = null;

        lock (_stateLock)
        {
            foreach (var parameter in parameters)
            {
                _lastParameters.TryGetValue(parameter.Id, out var previous);
                _lastParameters[parameter.Id] = parameter;

                if (previous is null || !Equals(previous.Value, parameter.Value))
                {
                    parameterEvents.Add(new ParameterChangedEvent(deviceId, parameter, now, previous));
                }
            }

            if (cpuTemp >= HighTempThresholdC)
            {
                if (!_activeAlarms.ContainsKey(alarmId))
                {
                    var alarm = Alarm.Raise(
                        id: alarmId,
                        deviceId: deviceId,
                        code: "TEMP_HIGH",
                        severity: AlarmSeverity.Warning,
                        message: $"Simulated CPU temperature reached {cpuTemp:0.0} °C.",
                        raisedAt: now);

                    _activeAlarms[alarmId] = alarm;
                    raisedEvent = new AlarmRaisedEvent(deviceId, alarm, now);
                }
            }
            else if (_activeAlarms.Remove(alarmId, out var existing))
            {
                var cleared = existing.Clear(now);
                clearedEvent = new AlarmClearedEvent(deviceId, cleared, now);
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

        return parameters;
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
                    var polled = await PollParametersAsync(cancellationToken).ConfigureAwait(false);
                    return new CommandResult(command.Id, true, $"Polled {polled.Count} simulated parameters.", _timeProvider.GetUtcNow());

                case "acknowledge_alarm":
                {
                    if (command.Arguments is null || !command.Arguments.TryGetValue("alarmId", out var rawId) || rawId is null)
                    {
                        return new CommandResult(command.Id, false, "Missing required argument 'alarmId'.", _timeProvider.GetUtcNow());
                    }

                    var alarmId = Convert.ToString(rawId, CultureInfo.InvariantCulture) ?? string.Empty;
                    var ackedBy = command.Arguments.TryGetValue("acknowledgedBy", out var rawUser) && rawUser is not null
                        ? Convert.ToString(rawUser, CultureInfo.InvariantCulture)
                        : null;

                    await AcknowledgeAlarmAsync(alarmId, ackedBy, cancellationToken).ConfigureAwait(false);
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

        await StopAsync(CancellationToken.None).ConfigureAwait(false);
    }

    private async Task TransitionStateAsync(ConnectionState newState, CancellationToken cancellationToken)
    {
        ConnectionState previous;
        string deviceId;

        lock (_stateLock)
        {
            previous = _connectionState;
            if (previous == newState)
            {
                return;
            }

            _connectionState = newState;
            _device = _device with { ConnectionState = newState };
            deviceId = _device.Id;
        }

        await _eventBus.PublishAsync(
                new ConnectionStateChangedEvent(deviceId, previous, newState, _timeProvider.GetUtcNow()),
                cancellationToken)
            .ConfigureAwait(false);
    }
}
