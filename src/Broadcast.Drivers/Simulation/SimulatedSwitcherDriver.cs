using System.Globalization;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Core;

namespace Broadcast.Drivers.Simulation;

public sealed class SimulatedSwitcherDriver : IDeviceDriver, ISwitcherControl
{
    private static readonly string[] DefaultSourceLabels =
        ["CAM 1", "CAM 2", "CAM 3", "CAM 4", "PLAYOUT 1", "GFX 1", "REPLAY", "BARS"];

    private readonly IEventBus _eventBus;
    private readonly TimeProvider _timeProvider;
    private readonly object _stateLock = new();
    private readonly IReadOnlyList<SwitcherSource> _sources;

    private Device _device;
    private ConnectionState _connectionState = ConnectionState.Disconnected;
    private SwitcherState _state;
    private int _disposed;

    public SimulatedSwitcherDriver(
        Device device,
        IEventBus eventBus,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(eventBus);

        _device = device;
        _eventBus = eventBus;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _sources = BuildSources(device.Metadata);

        var initialPreview = _sources.Count > 1 ? 1 : 0;
        _state = new SwitcherState(
            DeviceId: device.Id,
            ProgramSourceIndex: 0,
            PreviewSourceIndex: initialPreview,
            Sources: _sources,
            LastTransition: SwitcherTransitionType.Cut,
            UpdatedAt: _timeProvider.GetUtcNow());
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

        SwitcherState snapshot;
        lock (_stateLock)
        {
            snapshot = _state;
        }

        await _eventBus.PublishAsync(
                new SwitcherStateChangedEvent(_device.Id, snapshot, _timeProvider.GetUtcNow()),
                cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        await TransitionStateAsync(ConnectionState.Disconnected, cancellationToken).ConfigureAwait(false);
    }

    public Task<SwitcherState> GetStateAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_stateLock)
        {
            return Task.FromResult(_state);
        }
    }

    public async Task<SwitcherState> SelectPreviewAsync(int sourceIndex, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        cancellationToken.ThrowIfCancellationRequested();
        ValidateSourceIndex(sourceIndex);

        var now = _timeProvider.GetUtcNow();
        SwitcherState previous;
        SwitcherState updated;

        lock (_stateLock)
        {
            previous = _state;
            updated = previous with
            {
                PreviewSourceIndex = sourceIndex,
                UpdatedAt = now
            };
            _state = updated;
        }

        await _eventBus.PublishAsync(
                new SwitcherStateChangedEvent(_device.Id, updated, now, previous),
                cancellationToken)
            .ConfigureAwait(false);

        return updated;
    }

    public async Task<SwitcherState> SelectProgramAsync(int sourceIndex, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        cancellationToken.ThrowIfCancellationRequested();
        ValidateSourceIndex(sourceIndex);

        var now = _timeProvider.GetUtcNow();
        SwitcherState previous;
        SwitcherState updated;

        lock (_stateLock)
        {
            previous = _state;
            updated = previous with
            {
                ProgramSourceIndex = sourceIndex,
                UpdatedAt = now
            };
            _state = updated;
        }

        await _eventBus.PublishAsync(
                new SwitcherStateChangedEvent(_device.Id, updated, now, previous),
                cancellationToken)
            .ConfigureAwait(false);

        return updated;
    }

    public async Task<SwitcherState> CutAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        cancellationToken.ThrowIfCancellationRequested();

        var now = _timeProvider.GetUtcNow();
        SwitcherState previous;
        SwitcherState updated;

        lock (_stateLock)
        {
            previous = _state;
            updated = previous with
            {
                ProgramSourceIndex = previous.PreviewSourceIndex,
                PreviewSourceIndex = previous.ProgramSourceIndex,
                LastTransition = SwitcherTransitionType.Cut,
                UpdatedAt = now
            };
            _state = updated;
        }

        await _eventBus.PublishAsync(
                new SwitcherStateChangedEvent(_device.Id, updated, now, previous),
                cancellationToken)
            .ConfigureAwait(false);

        return updated;
    }

    public async Task<CommandResult> ExecuteCommandAsync(Command command, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        ArgumentNullException.ThrowIfNull(command);

        var action = command.Action.Trim().ToLowerInvariant();
        try
        {
            switch (action)
            {
                case "preview":
                {
                    var src = GetRequiredIntArg(command, "source");
                    var updated = await SelectPreviewAsync(src, cancellationToken).ConfigureAwait(false);
                    return new CommandResult(command.Id, true, $"Preview set to source {updated.PreviewSourceIndex}.", _timeProvider.GetUtcNow());
                }

                case "program":
                {
                    var src = GetRequiredIntArg(command, "source");
                    var updated = await SelectProgramAsync(src, cancellationToken).ConfigureAwait(false);
                    return new CommandResult(command.Id, true, $"Program set to source {updated.ProgramSourceIndex}.", _timeProvider.GetUtcNow());
                }

                case "cut":
                {
                    var updated = await CutAsync(cancellationToken).ConfigureAwait(false);
                    return new CommandResult(command.Id, true, $"CUT executed (PGM={updated.ProgramSourceIndex}, PVW={updated.PreviewSourceIndex}).", _timeProvider.GetUtcNow());
                }

                default:
                    return new CommandResult(command.Id, false, $"Unsupported command action '{command.Action}'.", _timeProvider.GetUtcNow());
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

    private void ValidateSourceIndex(int sourceIndex)
    {
        if (sourceIndex < 0 || sourceIndex >= _sources.Count)
        {
            throw new ArgumentOutOfRangeException(
                nameof(sourceIndex),
                sourceIndex,
                $"Source index out of range (0..{_sources.Count - 1}).");
        }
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

    private static IReadOnlyList<SwitcherSource> BuildSources(IReadOnlyDictionary<string, string>? metadata)
    {
        if (metadata is not null &&
            metadata.TryGetValue("sourceLabels", out var rawLabels) &&
            !string.IsNullOrWhiteSpace(rawLabels))
        {
            var split = rawLabels
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToArray();
            if (split.Length >= 2)
            {
                return split.Select((label, idx) => new SwitcherSource(idx, label)).ToArray();
            }
        }

        var count = DefaultSourceLabels.Length;
        if (metadata is not null &&
            metadata.TryGetValue("sourceCount", out var rawCount) &&
            int.TryParse(rawCount, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) &&
            parsed is >= 2 and <= 32)
        {
            count = parsed;
        }

        var list = new List<SwitcherSource>(count);
        for (var i = 0; i < count; i++)
        {
            var label = i < DefaultSourceLabels.Length ? DefaultSourceLabels[i] : $"SRC {i + 1}";
            list.Add(new SwitcherSource(i, label));
        }
        return list;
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
