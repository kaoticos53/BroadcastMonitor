using System.Globalization;
using System.Text.Json;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Core;
using Broadcast.Protocols.TslUmd;

namespace Broadcast.Drivers.TslUmd;

public sealed class TslUmdDriver : IDeviceDriver, ITallyDisplay
{
    public const string ConnectionLostAlarmCode = "CONNECTION_LOST";
    public static readonly TimeSpan DefaultReconnectDelay = TimeSpan.FromMilliseconds(500);

    private readonly ITransport _transport;
    private readonly IEventBus _eventBus;
    private readonly TslUmdCodec _codec;
    private readonly TslUmdVersion _version;
    private readonly bool _useDleStx;
    private readonly byte _defaultBrightness;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _reconnectDelay;

    private readonly object _stateLock = new();
    private readonly Dictionary<DisplayKey, UmdUpdate> _displays = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    private Device _device;
    private ConnectionState _lastConnectionState;
    private Alarm? _connectionLostAlarm;
    private CancellationTokenSource? _loopCts;
    private Task? _readLoopTask;
    private int _disposed;

    public TslUmdDriver(
        Device device,
        ITransport transport,
        IEventBus eventBus,
        TslUmdCodec? codec = null,
        TslUmdVersion version = TslUmdVersion.V50,
        bool useDleStx = false,
        byte defaultBrightness = TslUmdConstants.MaxBrightness,
        TimeProvider? timeProvider = null,
        TimeSpan? reconnectDelay = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(eventBus);

        if (defaultBrightness > TslUmdConstants.MaxBrightness)
        {
            throw new ArgumentOutOfRangeException(nameof(defaultBrightness), $"Brightness must be between 0 and {TslUmdConstants.MaxBrightness}.");
        }

        _device = device;
        _transport = transport;
        _eventBus = eventBus;
        _version = version;
        _codec = codec ?? new TslUmdCodec(version);
        _useDleStx = version == TslUmdVersion.V50 && useDleStx;
        _defaultBrightness = defaultBrightness;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _reconnectDelay = reconnectDelay ?? DefaultReconnectDelay;
        _lastConnectionState = transport.State;

        _transport.StateChanged += OnTransportStateChanged;
    }

    public TslUmdVersion Version => _version;

    public bool UseDleStx => _useDleStx;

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

        await _transport.DisconnectAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task<IReadOnlyList<UmdUpdate>> GetDisplaysAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_stateLock)
        {
            IReadOnlyList<UmdUpdate> snapshot = _displays.Values
                .OrderBy(d => d.Screen)
                .ThenBy(d => d.Index)
                .ToArray();
            return Task.FromResult(snapshot);
        }
    }

    public async Task SendUmdAsync(UmdUpdate update, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        ArgumentNullException.ThrowIfNull(update);

        var message = new TslUmdMessage(
            Version: _version,
            Update: update,
            Brightness: _defaultBrightness,
            UseDleStx: _useDleStx);

        var encoded = _codec.Encode(message);

        await _sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _transport.SendAsync(encoded, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _sendLock.Release();
        }

        await ApplyAndPublishUpdateAsync(update, cancellationToken).ConfigureAwait(false);
    }

    public async Task<CommandResult> ExecuteCommandAsync(
        Command command,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        ArgumentNullException.ThrowIfNull(command);

        if (!string.Equals(command.Action.Trim(), "send_umd", StringComparison.OrdinalIgnoreCase))
        {
            return new CommandResult(
                command.Id,
                Succeeded: false,
                Message: $"Unsupported TSL UMD command action '{command.Action}'.",
                CompletedAt: _timeProvider.GetUtcNow());
        }

        try
        {
            var args = command.Arguments;
            var index = ReadIntArg(args, "index", 0);
            var screen = ReadIntArg(args, "screen", 0);
            var text = ReadStringArg(args, "text", string.Empty);
            var left = ReadTallyArg(args, "leftTally", TallyState.Off);
            var right = ReadTallyArg(args, "rightTally", TallyState.Off);
            var textTally = ReadTallyArg(args, "textTally", TallyState.Off);

            await SendUmdAsync(new UmdUpdate(index, text, left, right, textTally, screen), cancellationToken)
                .ConfigureAwait(false);

            return new CommandResult(
                command.Id,
                Succeeded: true,
                Message: $"Sent TSL UMD update to screen {screen}, index {index}.",
                CompletedAt: _timeProvider.GetUtcNow());
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new CommandResult(command.Id, Succeeded: false, Message: ex.Message, CompletedAt: _timeProvider.GetUtcNow());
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

    private async Task RunReadLoopAsync(CancellationToken cancellationToken)
    {
        var receiveBuffer = new byte[TslUmdConstants.V50MaxPacketLength * 2];

        while (!cancellationToken.IsCancellationRequested)
        {
            if (_transport.State != ConnectionState.Connected)
            {
                try
                {
                    await Task.Delay(_reconnectDelay, _timeProvider, cancellationToken).ConfigureAwait(false);
                    _codec.ResetBuffer();
                    await _transport.ConnectAsync(cancellationToken).ConfigureAwait(false);
                    await ClearConnectionLostAlarmAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch
                {
                    await RaiseConnectionLostAlarmAsync("TSL UMD reconnect attempt failed.", cancellationToken).ConfigureAwait(false);
                }

                continue;
            }

            try
            {
                var bytesRead = await _transport.ReceiveAsync(receiveBuffer, cancellationToken).ConfigureAwait(false);
                if (bytesRead <= 0)
                {
                    await RaiseConnectionLostAlarmAsync("TSL UMD connection closed by remote peer.", cancellationToken).ConfigureAwait(false);
                    continue;
                }

                var messages = _codec.Feed(receiveBuffer.AsSpan(0, bytesRead));
                foreach (var message in messages)
                {
                    await ApplyAndPublishUpdateAsync(message.Update, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (TimeoutException)
            {
                // Idle read timeout is expected for UDP/TCP tally listeners.
            }
            catch (Exception ex)
            {
                await RaiseConnectionLostAlarmAsync($"TSL UMD connection lost: {ex.Message}", cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task ApplyAndPublishUpdateAsync(UmdUpdate update, CancellationToken cancellationToken)
    {
        UmdUpdate? previous;
        string deviceId;
        var key = new DisplayKey(update.Screen, update.Index);

        lock (_stateLock)
        {
            _displays.TryGetValue(key, out previous);
            _displays[key] = update;
            deviceId = _device.Id;
        }

        await _eventBus.PublishAsync(
                new TallyChangedEvent(deviceId, update, _timeProvider.GetUtcNow(), previous),
                cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task RaiseConnectionLostAlarmAsync(string reason, CancellationToken cancellationToken)
    {
        Alarm? alarmToPublish = null;
        string deviceId;

        lock (_stateLock)
        {
            deviceId = _device.Id;
            if (_connectionLostAlarm is null)
            {
                var alarmId = $"{deviceId}:{ConnectionLostAlarmCode}";
                _connectionLostAlarm = Alarm.Raise(
                    alarmId,
                    deviceId,
                    ConnectionLostAlarmCode,
                    AlarmSeverity.Critical,
                    reason,
                    _timeProvider.GetUtcNow());
                alarmToPublish = _connectionLostAlarm;
            }
        }

        if (alarmToPublish is not null)
        {
            await _eventBus.PublishAsync(
                    new AlarmRaisedEvent(deviceId, alarmToPublish, alarmToPublish.RaisedAt),
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private async Task ClearConnectionLostAlarmAsync(CancellationToken cancellationToken)
    {
        Alarm? clearedAlarm = null;
        string deviceId;

        lock (_stateLock)
        {
            deviceId = _device.Id;
            if (_connectionLostAlarm is not null)
            {
                clearedAlarm = _connectionLostAlarm.Clear(_timeProvider.GetUtcNow());
                _connectionLostAlarm = null;
            }
        }

        if (clearedAlarm is not null)
        {
            await _eventBus.PublishAsync(
                    new AlarmClearedEvent(deviceId, clearedAlarm, clearedAlarm.ClearedAt!.Value),
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private void OnTransportStateChanged(object? sender, ConnectionState newState)
    {
        ConnectionState previous;
        string deviceId;

        lock (_stateLock)
        {
            previous = _lastConnectionState;
            if (previous == newState)
            {
                return;
            }

            _lastConnectionState = newState;
            _device = _device with { ConnectionState = newState };
            deviceId = _device.Id;
        }

        _ = _eventBus.PublishAsync(
            new ConnectionStateChangedEvent(deviceId, previous, newState, _timeProvider.GetUtcNow()));
    }

    private static int ReadIntArg(IReadOnlyDictionary<string, object?>? args, string key, int defaultValue)
    {
        if (args is null || !args.TryGetValue(key, out var raw) || raw is null)
        {
            return defaultValue;
        }

        return raw switch
        {
            int i => i,
            long l => (int)l,
            JsonElement el when el.ValueKind == JsonValueKind.Number => el.GetInt32(),
            _ => int.Parse(Convert.ToString(raw, CultureInfo.InvariantCulture) ?? "0", CultureInfo.InvariantCulture)
        };
    }

    private static string ReadStringArg(IReadOnlyDictionary<string, object?>? args, string key, string defaultValue)
    {
        if (args is null || !args.TryGetValue(key, out var raw) || raw is null)
        {
            return defaultValue;
        }

        return raw is JsonElement el && el.ValueKind == JsonValueKind.String
            ? el.GetString() ?? defaultValue
            : Convert.ToString(raw, CultureInfo.InvariantCulture) ?? defaultValue;
    }

    private static TallyState ReadTallyArg(IReadOnlyDictionary<string, object?>? args, string key, TallyState defaultValue)
    {
        if (args is null || !args.TryGetValue(key, out var raw) || raw is null)
        {
            return defaultValue;
        }

        if (raw is TallyState state)
        {
            return state;
        }

        var text = raw is JsonElement el ? el.ToString() : Convert.ToString(raw, CultureInfo.InvariantCulture);
        return Enum.TryParse<TallyState>(text, ignoreCase: true, out var parsed)
            ? parsed
            : throw new FormatException($"Invalid TallyState value '{text}' for argument '{key}'.");
    }

    private readonly record struct DisplayKey(int Screen, int Index);
}
