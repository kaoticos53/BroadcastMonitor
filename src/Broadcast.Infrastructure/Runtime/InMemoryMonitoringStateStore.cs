using System.Collections.Concurrent;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Core;

namespace Broadcast.Infrastructure.Runtime;

public sealed class InMemoryMonitoringStateStore : IMonitoringStateStore
{
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, Parameter>> _parameters = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<CrosspointKey, Crosspoint>> _crosspoints = new(StringComparer.Ordinal);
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

    public ConnectionState? GetConnectionState(string deviceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        return _connectionStates.TryGetValue(deviceId, out var state) ? state : null;
    }

    private readonly record struct CrosspointKey(string Level, int DestinationIndex);
}
