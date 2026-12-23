using System.Globalization;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Core;

namespace Broadcast.Drivers.Simulation;

public sealed class SimulatedSignalSourceDriver : IDeviceDriver, ISignalSourceProvider, ITelemetryProvider, IAlarmSource
{
    private const string LosAlarmCode = "SIGNAL_LOS";
    private const string SyncAlarmCode = "SYNC_LOST";

    private readonly IEventBus _eventBus;
    private readonly TimeProvider _timeProvider;
    private readonly object _stateLock = new();
    private readonly Dictionary<int, SignalEssence> _essences = new();
    private readonly Dictionary<string, Alarm> _activeAlarms = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Parameter> _lastParameters = new(StringComparer.Ordinal);

    private Device _device;
    private ConnectionState _connectionState = ConnectionState.Disconnected;
    private int _disposed;

    public SimulatedSignalSourceDriver(
        Device device,
        IEventBus eventBus,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(eventBus);

        _device = device;
        _eventBus = eventBus;
        _timeProvider = timeProvider ?? TimeProvider.System;

        InitializeDefaults();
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

        SignalEssence[] snapshot;
        lock (_stateLock)
        {
            snapshot = _essences.Values.OrderBy(e => e.SourcePortIndex).ToArray();
        }

        var now = _timeProvider.GetUtcNow();
        foreach (var essence in snapshot)
        {
            await _eventBus.PublishAsync(
                    new SignalEssenceChangedEvent(_device.Id, essence, now),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        await PollParametersAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        await TransitionStateAsync(ConnectionState.Disconnected, cancellationToken).ConfigureAwait(false);
    }

    public Task<IReadOnlyList<SignalEssence>> GetOutputEssencesAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_stateLock)
        {
            IReadOnlyList<SignalEssence> snapshot = _essences.Values.OrderBy(e => e.SourcePortIndex).ToArray();
            return Task.FromResult(snapshot);
        }
    }

    public async Task<SignalEssence> SetSimulatedSignalStateAsync(
        int portIndex,
        SignalPresence presence,
        bool syncLocked = true,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        cancellationToken.ThrowIfCancellationRequested();

        var now = _timeProvider.GetUtcNow();
        SignalEssence previous;
        SignalEssence updated;
        AlarmRaisedEvent? losRaised = null;
        AlarmClearedEvent? losCleared = null;
        AlarmRaisedEvent? syncRaised = null;
        AlarmClearedEvent? syncCleared = null;

        lock (_stateLock)
        {
            if (!_essences.TryGetValue(portIndex, out previous!))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(portIndex),
                    portIndex,
                    $"Port index {portIndex} does not exist on signal source '{_device.Id}'.");
            }

            var audioLevel = presence == SignalPresence.LossOfSignal
                ? (double?)null
                : presence == SignalPresence.Black
                    ? -60.0
                    : -20.0;

            updated = previous with
            {
                Presence = presence,
                SyncLocked = syncLocked,
                AudioLevelDbfs = audioLevel,
                UpdatedAt = now
            };
            _essences[portIndex] = updated;

            var losAlarmId = $"{_device.Id}:los:{portIndex}";
            if (presence == SignalPresence.LossOfSignal)
            {
                if (!_activeAlarms.ContainsKey(losAlarmId))
                {
                    var alarm = Alarm.Raise(
                        losAlarmId,
                        _device.Id,
                        LosAlarmCode,
                        AlarmSeverity.Critical,
                        $"Loss of signal on '{updated.SignalName}' (Out {portIndex}).",
                        now);
                    _activeAlarms[losAlarmId] = alarm;
                    losRaised = new AlarmRaisedEvent(_device.Id, alarm, now);
                }
            }
            else if (_activeAlarms.Remove(losAlarmId, out var existingLos))
            {
                losCleared = new AlarmClearedEvent(_device.Id, existingLos.Clear(now), now);
            }

            var syncAlarmId = $"{_device.Id}:sync:{portIndex}";
            if (!syncLocked)
            {
                if (!_activeAlarms.ContainsKey(syncAlarmId))
                {
                    var alarm = Alarm.Raise(
                        syncAlarmId,
                        _device.Id,
                        SyncAlarmCode,
                        AlarmSeverity.Warning,
                        $"Sync lock lost on '{updated.SignalName}' (Out {portIndex}).",
                        now);
                    _activeAlarms[syncAlarmId] = alarm;
                    syncRaised = new AlarmRaisedEvent(_device.Id, alarm, now);
                }
            }
            else if (_activeAlarms.Remove(syncAlarmId, out var existingSync))
            {
                syncCleared = new AlarmClearedEvent(_device.Id, existingSync.Clear(now), now);
            }
        }

        await _eventBus.PublishAsync(
                new SignalEssenceChangedEvent(_device.Id, updated, now, previous),
                cancellationToken)
            .ConfigureAwait(false);

        if (losRaised is not null) await _eventBus.PublishAsync(losRaised, cancellationToken).ConfigureAwait(false);
        if (losCleared is not null) await _eventBus.PublishAsync(losCleared, cancellationToken).ConfigureAwait(false);
        if (syncRaised is not null) await _eventBus.PublishAsync(syncRaised, cancellationToken).ConfigureAwait(false);
        if (syncCleared is not null) await _eventBus.PublishAsync(syncCleared, cancellationToken).ConfigureAwait(false);

        await PollParametersAsync(cancellationToken).ConfigureAwait(false);
        return updated;
    }

    public async Task<SignalEssence> SetSignalNameAsync(
        int portIndex,
        string signalName,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(signalName);

        var trimmed = signalName.Trim();
        if (trimmed.Contains('\r') || trimmed.Contains('\n'))
        {
            throw new ArgumentException("Signal name cannot contain newline characters.", nameof(signalName));
        }

        var now = _timeProvider.GetUtcNow();
        SignalEssence previous;
        SignalEssence updated;

        lock (_stateLock)
        {
            if (!_essences.TryGetValue(portIndex, out previous!))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(portIndex),
                    portIndex,
                    $"Port index {portIndex} does not exist on signal source '{_device.Id}'.");
            }

            updated = previous with
            {
                SignalName = trimmed,
                UpdatedAt = now
            };
            _essences[portIndex] = updated;
        }

        await _eventBus.PublishAsync(
                new SignalEssenceChangedEvent(_device.Id, updated, now, previous),
                cancellationToken)
            .ConfigureAwait(false);

        return updated;
    }

    public async Task<IReadOnlyList<Parameter>> PollParametersAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        cancellationToken.ThrowIfCancellationRequested();

        var now = _timeProvider.GetUtcNow();
        var parameterEvents = new List<ParameterChangedEvent>(3);
        Parameter[] snapshot;

        lock (_stateLock)
        {
            var primary = _essences.TryGetValue(0, out var first) ? first : _essences.Values.First();
            snapshot =
            [
                new Parameter(_device.Id, "signal_presence", "Signal Presence", primary.Presence.ToString(), now, null, true, PortIndex: primary.SourcePortIndex, PortDirection: RouterPortDirection.Output, Category: "Signal"),
                new Parameter(_device.Id, "sync_locked", "Sync Locked", primary.SyncLocked, now, null, true, PortIndex: primary.SourcePortIndex, PortDirection: RouterPortDirection.Output, Category: "Sync"),
                new Parameter(_device.Id, "audio_level_dbfs", "Audio Level", primary.AudioLevelDbfs ?? -99.0, now, "dBFS", primary.AudioLevelDbfs.HasValue, PortIndex: primary.SourcePortIndex, PortDirection: RouterPortDirection.Output, Category: "Audio")
            ];

            foreach (var p in snapshot)
            {
                _lastParameters.TryGetValue(p.Id, out var prev);
                _lastParameters[p.Id] = p;
                if (prev is null || !Equals(prev.Value, p.Value))
                {
                    parameterEvents.Add(new ParameterChangedEvent(_device.Id, p, now, prev));
                }
            }
        }

        foreach (var ev in parameterEvents)
        {
            await _eventBus.PublishAsync(ev, cancellationToken).ConfigureAwait(false);
        }

        return snapshot;
    }

    public Task<IReadOnlyList<Alarm>> GetActiveAlarmsAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_stateLock)
        {
            IReadOnlyList<Alarm> snapshot = _activeAlarms.Values.ToArray();
            return Task.FromResult(snapshot);
        }
    }

    public Task<Alarm> AcknowledgeAlarmAsync(
        string alarmId,
        string? acknowledgedBy = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var now = _timeProvider.GetUtcNow();
        lock (_stateLock)
        {
            if (!_activeAlarms.TryGetValue(alarmId, out var existing))
            {
                throw new InvalidOperationException($"Active alarm '{alarmId}' was not found on device '{_device.Id}'.");
            }

            var acked = existing.Acknowledge(acknowledgedBy, now);
            _activeAlarms[alarmId] = acked;
            return Task.FromResult(acked);
        }
    }

    public async Task<CommandResult> ExecuteCommandAsync(Command command, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        ArgumentNullException.ThrowIfNull(command);

        if (string.Equals(command.Action, "set_signal_name", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var port = command.Arguments is not null && command.Arguments.TryGetValue("portIndex", out var rawPort) && rawPort is not null
                    ? Convert.ToInt32(rawPort, CultureInfo.InvariantCulture)
                    : 0;
                var nameRaw = command.Arguments is not null && command.Arguments.TryGetValue("signalName", out var rawName)
                    ? rawName?.ToString()
                    : null;
                if (string.IsNullOrWhiteSpace(nameRaw))
                {
                    return new CommandResult(command.Id, false, "'signalName' argument is required.", _timeProvider.GetUtcNow());
                }

                var updated = await SetSignalNameAsync(port, nameRaw, cancellationToken).ConfigureAwait(false);
                return new CommandResult(command.Id, true, $"Signal port {port} renamed to '{updated.SignalName}'.", _timeProvider.GetUtcNow());
            }
            catch (Exception ex)
            {
                return new CommandResult(command.Id, false, ex.Message, _timeProvider.GetUtcNow());
            }
        }

        if (!string.Equals(command.Action, "set_signal", StringComparison.OrdinalIgnoreCase))
        {
            return new CommandResult(command.Id, false, $"Unsupported command action '{command.Action}'.", _timeProvider.GetUtcNow());
        }

        try
        {
            var port = command.Arguments is not null && command.Arguments.TryGetValue("portIndex", out var rawPort) && rawPort is not null
                ? Convert.ToInt32(rawPort, CultureInfo.InvariantCulture)
                : 0;
            var presenceRaw = command.Arguments is not null && command.Arguments.TryGetValue("presence", out var rawPres)
                ? rawPres?.ToString()
                : null;
            var presence = Enum.TryParse<SignalPresence>(presenceRaw, ignoreCase: true, out var parsedPresence)
                ? parsedPresence
                : SignalPresence.Present;
            var sync = command.Arguments is null || !command.Arguments.TryGetValue("syncLocked", out var rawSync) || rawSync is null
                || Convert.ToBoolean(rawSync, CultureInfo.InvariantCulture);

            var updated = await SetSimulatedSignalStateAsync(port, presence, sync, cancellationToken).ConfigureAwait(false);
            return new CommandResult(command.Id, true, $"Signal port {port} set to {updated.Presence} (sync={updated.SyncLocked}).", _timeProvider.GetUtcNow());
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

    private void InitializeDefaults()
    {
        var metadata = _device.Metadata;
        var signalName = GetSetting(metadata, "signalName") ?? _device.Name;
        var videoFormat = GetSetting(metadata, "videoFormat") ?? "1080p50";
        var mediaLabel = GetSetting(metadata, "mediaLabel") ?? "3G-SDI";
        var audioChannels = ParseInt(metadata, "audioChannels", 0, 64, 8);
        var portCount = ParseInt(metadata, "portCount", 1, 8, 1);
        var now = _timeProvider.GetUtcNow();

        for (var i = 0; i < portCount; i++)
        {
            var label = portCount == 1 ? signalName : $"{signalName} CH{i + 1}";
            _essences[i] = new SignalEssence(
                SourceDeviceId: _device.Id,
                SourcePortIndex: i,
                SignalName: label,
                VideoFormat: videoFormat,
                MediaLabel: mediaLabel,
                Presence: SignalPresence.Present,
                AudioChannels: audioChannels,
                AudioLevelDbfs: -20.0,
                SyncLocked: true,
                TallyState: TallyState.Off,
                UpdatedAt: now);
        }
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

    private static string? GetSetting(IReadOnlyDictionary<string, string>? metadata, string key) =>
        metadata is not null && metadata.TryGetValue(key, out var val) && !string.IsNullOrWhiteSpace(val)
            ? val.Trim()
            : null;

    private static int ParseInt(IReadOnlyDictionary<string, string>? metadata, string key, int min, int max, int fallback)
    {
        var raw = GetSetting(metadata, key);
        if (raw is null || !int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            return fallback;
        }
        return Math.Clamp(parsed, min, max);
    }
}
