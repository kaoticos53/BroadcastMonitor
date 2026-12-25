using Broadcast.Contracts.Events;
using Broadcast.Core;

namespace Broadcast.Contracts;

public interface IMonitoringStateStore
{
    void Apply(IDomainEvent domainEvent);
    IReadOnlyList<Parameter> GetParameters(string deviceId);
    IReadOnlyList<Crosspoint> GetCrosspoints(string deviceId);
    RouterConfigurationSnapshot? GetRouterConfiguration(string deviceId);
    SwitcherState? GetSwitcherState(string deviceId);
    MediaRecorderState? GetMediaRecorderState(string deviceId);
    IntercomPanelState? GetIntercomState(string deviceId);
    IReadOnlyList<SignalEssence> GetSignalEssences(string deviceId);
    IReadOnlyDictionary<(string DeviceId, int PortIndex), SignalEssence> GetAllSignalEssences();
    ConnectionState? GetConnectionState(string deviceId);
}
