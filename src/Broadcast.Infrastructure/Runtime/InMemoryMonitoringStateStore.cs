using System.Collections.Concurrent;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Core;

namespace Broadcast.Infrastructure.Runtime;

public sealed class InMemoryMonitoringStateStore : IMonitoringStateStore
{
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, Parameter>> _parameters = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<CrosspointKey, Crosspoint>> _crosspoints = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, RouterConfigurationSnapshot> _routerConfigurations = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, SwitcherState> _switcherStates = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, MediaRecorderState> _recorderStates = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, IntercomPanelState> _intercomStates = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<(string DeviceId, int PortIndex), SignalEssence> _signalEssences = new();
    private readonly ConcurrentDictionary<string, ConnectionState> _connectionStates = new(StringComparer.Ordinal);

    public void Apply(IDomainEvent domainEvent)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);

        switch (domainEvent)
        {
            case ParameterChangedEvent parameterChanged:
            {
                var deviceParams = _parameters.GetOrAdd(
                    parameterChanged.DeviceId,
                    _ => new ConcurrentDictionary<string, Parameter>(StringComparer.Ordinal));
                deviceParams[parameterChanged.Parameter.Id] = parameterChanged.Parameter;
                break;
            }

            case CrosspointChangedEvent crosspointChanged:
            {
                var deviceXpts = _crosspoints.GetOrAdd(
                    crosspointChanged.DeviceId,
                    _ => new ConcurrentDictionary<CrosspointKey, Crosspoint>());
                var key = new CrosspointKey(
                    crosspointChanged.Crosspoint.Level,
                    crosspointChanged.Crosspoint.DestinationIndex);
                deviceXpts[key] = crosspointChanged.Crosspoint;
                break;
            }

            case ConnectionStateChangedEvent stateChanged:
                _connectionStates[stateChanged.DeviceId] = stateChanged.CurrentState;
                break;

            case RouterConfigurationChangedEvent routerConfigChanged:
                _routerConfigurations[routerConfigChanged.DeviceId] = routerConfigChanged.Configuration;
                break;

            case SwitcherStateChangedEvent switcherChanged:
                _switcherStates[switcherChanged.DeviceId] = switcherChanged.State;
                break;

            case MediaRecorderStateChangedEvent recorderChanged:
                _recorderStates[recorderChanged.DeviceId] = recorderChanged.State;
                break;

            case IntercomStateChangedEvent intercomChanged:
                _intercomStates[intercomChanged.DeviceId] = intercomChanged.State;
                break;

            case SignalEssenceChangedEvent essenceChanged:
                _signalEssences[(essenceChanged.DeviceId, essenceChanged.Essence.SourcePortIndex)] = essenceChanged.Essence;
                break;
        }
    }

    public IReadOnlyList<Parameter> GetParameters(string deviceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);

        if (!_parameters.TryGetValue(deviceId, out var deviceParams))
        {
            return Array.Empty<Parameter>();
        }

        return deviceParams.Values
            .OrderBy(p => p.Id, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public IReadOnlyList<Crosspoint> GetCrosspoints(string deviceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);

        if (!_crosspoints.TryGetValue(deviceId, out var deviceXpts))
        {
            return Array.Empty<Crosspoint>();
        }

        return deviceXpts.Values
            .OrderBy(c => c.Level, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.DestinationIndex)
            .ToArray();
    }

    public RouterConfigurationSnapshot? GetRouterConfiguration(string deviceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        return _routerConfigurations.TryGetValue(deviceId, out var config) ? config : null;
    }

    public SwitcherState? GetSwitcherState(string deviceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        return _switcherStates.TryGetValue(deviceId, out var state) ? state : null;
    }

    public MediaRecorderState? GetMediaRecorderState(string deviceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        return _recorderStates.TryGetValue(deviceId, out var state) ? state : null;
    }

    public IntercomPanelState? GetIntercomState(string deviceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        return _intercomStates.TryGetValue(deviceId, out var state) ? state : null;
    }

    public IReadOnlyList<SignalEssence> GetSignalEssences(string deviceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        return _signalEssences
            .Where(kvp => string.Equals(kvp.Key.DeviceId, deviceId, StringComparison.Ordinal))
            .Select(kvp => kvp.Value)
            .OrderBy(e => e.SourcePortIndex)
            .ToArray();
    }

    public IReadOnlyDictionary<(string DeviceId, int PortIndex), SignalEssence> GetAllSignalEssences() =>
        new Dictionary<(string DeviceId, int PortIndex), SignalEssence>(_signalEssences);

    public ConnectionState? GetConnectionState(string deviceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        return _connectionStates.TryGetValue(deviceId, out var state) ? state : null;
    }

    private readonly record struct CrosspointKey(string Level, int DestinationIndex);
}
