using Broadcast.Contracts.Events;
using Broadcast.Core;

namespace Broadcast.Contracts;

public interface IMonitoringStateStore
{
    void Apply(IDomainEvent domainEvent);
    IReadOnlyList<Parameter> GetParameters(string deviceId);
    IReadOnlyList<Crosspoint> GetCrosspoints(string deviceId);
    ConnectionState? GetConnectionState(string deviceId);
}
