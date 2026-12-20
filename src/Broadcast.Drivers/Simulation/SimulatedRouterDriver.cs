using System.Globalization;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Core;

namespace Broadcast.Drivers.Simulation;

public sealed class SimulatedRouterDriver : IDeviceDriver, IRouterControl, IRouterLockControl
{
    private const string DefaultLevel = "Video";

    private static readonly string[] DefaultInputLabels =
        ["CAM 1", "CAM 2", "CAM 3", "CAM 4", "GFX 1", "VTR 1", "REPLAY", "BARS"];

    private static readonly string[] DefaultOutputLabels =
        ["PGM", "PVW", "AUX 1", "AUX 2", "AUX 3", "AUX 4", "AUX 5", "AUX 6"];

    private readonly IEventBus _eventBus;
    private readonly TimeProvider _timeProvider;
    private readonly object _stateLock = new();
    private readonly List<RouterPort> _ports = new();
    private readonly Dictionary<int, Crosspoint> _crosspoints = new();

    private Device _device;
    private ConnectionState _connectionState = ConnectionState.Disconnected;
    private int _disposed;

    public SimulatedRouterDriver(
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

        Crosspoint[] snapshot;
        lock (_stateLock)
        {
            snapshot = _crosspoints.Values.OrderBy(c => c.DestinationIndex).ToArray();
        }

        var now = _timeProvider.GetUtcNow();
        foreach (var crosspoint in snapshot)
        {
            await _eventBus.PublishAsync(
                    new CrosspointChangedEvent(_device.Id, crosspoint, now),
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        await TransitionStateAsync(ConnectionState.Disconnected, cancellationToken).ConfigureAwait(false);
    }

    public Task<IReadOnlyList<RouterPort>> GetPortsAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_stateLock)
        {
            IReadOnlyList<RouterPort> snapshot = _ports.ToArray();
            return Task.FromResult(snapshot);
        }
    }

    public Task<IReadOnlyList<Crosspoint>> GetCrosspointsAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_stateLock)
        {
            IReadOnlyList<Crosspoint> snapshot = _crosspoints.Values
                .OrderBy(c => c.DestinationIndex)
                .ToArray();
            return Task.FromResult(snapshot);
        }
    }

    public async Task<Crosspoint> RouteAsync(
        int destinationIndex,
        int sourceIndex,
        string level = DefaultLevel,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        cancellationToken.ThrowIfCancellationRequested();

        if (!string.Equals(level, DefaultLevel, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentOutOfRangeException(nameof(level), level, "Simulated router supports only 'Video' level.");
        }

        if (destinationIndex < 0 || destinationIndex >= DefaultOutputLabels.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(destinationIndex), destinationIndex, "Destination index out of range (0..7).");
        }

        if (sourceIndex < 0 || sourceIndex >= DefaultInputLabels.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(sourceIndex), sourceIndex, "Source index out of range (0..7).");
        }

        var now = _timeProvider.GetUtcNow();
        Crosspoint previous;
        Crosspoint updated;

        lock (_stateLock)
        {
            previous = _crosspoints[destinationIndex];
            if (previous.IsLocked)
            {
                throw new InvalidOperationException(
                    $"Destination {destinationIndex} ({DefaultOutputLabels[destinationIndex]}) is locked.");
            }

            updated = previous with
            {
                SourceIndex = sourceIndex,
                UpdatedAt = now
            };
            _crosspoints[destinationIndex] = updated;
        }

        await _eventBus.PublishAsync(
                new CrosspointChangedEvent(_device.Id, updated, now, previous),
                cancellationToken)
            .ConfigureAwait(false);

        return updated;
    }

    public Task<Crosspoint> SetOutputLockAsync(
        int destinationIndex,
        bool isLocked,
        string level = DefaultLevel,
        bool forceUnlock = false,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        cancellationToken.ThrowIfCancellationRequested();

        if (!string.Equals(level, DefaultLevel, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentOutOfRangeException(nameof(level), level, "Simulated router supports only 'Video' level.");
        }

        return SetLockAsync(destinationIndex, isLocked, cancellationToken);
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
                case "route":
                {
                    var dest = GetRequiredIntArg(command, "destination");
                    var src = GetRequiredIntArg(command, "source");
                    var xpt = await RouteAsync(dest, src, DefaultLevel, cancellationToken).ConfigureAwait(false);
                    return new CommandResult(
                        command.Id,
                        true,
                        $"Routed destination {xpt.DestinationIndex} to source {xpt.SourceIndex}.",
                        _timeProvider.GetUtcNow());
                }

                case "lock":
                case "unlock":
                {
                    var dest = GetRequiredIntArg(command, "destination");
                    var locked = action == "lock";
                    var updated = await SetLockAsync(dest, locked, cancellationToken).ConfigureAwait(false);
                    return new CommandResult(
                        command.Id,
                        true,
                        $"Destination {updated.DestinationIndex} lock set to {updated.IsLocked}.",
                        _timeProvider.GetUtcNow());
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

    private void InitializeDefaults()
    {
        var now = _timeProvider.GetUtcNow();

        for (var i = 0; i < DefaultInputLabels.Length; i++)
        {
            _ports.Add(new RouterPort(i, DefaultInputLabels[i], RouterPortDirection.Input, DefaultLevel, IsLocked: false));
        }

        for (var i = 0; i < DefaultOutputLabels.Length; i++)
        {
            // AUX 6 (index 7) starts locked to demonstrate 409 Conflict lock enforcement.
            var isLocked = i == DefaultOutputLabels.Length - 1;
            _ports.Add(new RouterPort(i, DefaultOutputLabels[i], RouterPortDirection.Output, DefaultLevel, isLocked));
            _crosspoints[i] = new Crosspoint(_device.Id, i, i, DefaultLevel, isLocked, now);
        }
    }

    private async Task<Crosspoint> SetLockAsync(int destinationIndex, bool isLocked, CancellationToken cancellationToken)
    {
        if (destinationIndex < 0 || destinationIndex >= DefaultOutputLabels.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(destinationIndex), destinationIndex, "Destination index out of range (0..7).");
        }

        var now = _timeProvider.GetUtcNow();
        Crosspoint previous;
        Crosspoint updated;

        lock (_stateLock)
        {
            previous = _crosspoints[destinationIndex];
            updated = previous with { IsLocked = isLocked, UpdatedAt = now };
            _crosspoints[destinationIndex] = updated;

            var portIndex = _ports.FindIndex(p => p.Direction == RouterPortDirection.Output && p.Index == destinationIndex);
            if (portIndex >= 0)
            {
                _ports[portIndex] = _ports[portIndex] with { IsLocked = isLocked };
            }
        }

        if (previous.IsLocked != updated.IsLocked)
        {
            await _eventBus.PublishAsync(
                    new CrosspointChangedEvent(_device.Id, updated, now, previous),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        return updated;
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

    private static int GetRequiredIntArg(Command command, string name)
    {
        if (command.Arguments is null || !command.Arguments.TryGetValue(name, out var raw) || raw is null)
        {
            throw new ArgumentException($"Command '{command.Action}' requires integer argument '{name}'.");
        }

        return Convert.ToInt32(raw, CultureInfo.InvariantCulture);
    }
}
