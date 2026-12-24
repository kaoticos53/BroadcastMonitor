using Microsoft.AspNetCore.SignalR;

namespace Broadcast.Api.Hubs;

public static class MonitoringHubEvents
{
    public const string ParameterChanged = "ParameterChanged";
    public const string AlarmRaised = "AlarmRaised";
    public const string AlarmCleared = "AlarmCleared";
    public const string AlarmAcknowledged = "AlarmAcknowledged";
    public const string CrosspointChanged = "CrosspointChanged";
    public const string RouterInventoryChanged = "RouterInventoryChanged";
    public const string RouterConfigurationChanged = "RouterConfigurationChanged";
    public const string ConnectionStateChanged = "ConnectionStateChanged";
    public const string TallyChanged = "TallyChanged";
    public const string TopologyUpdated = "TopologyUpdated";
    public const string SwitcherStateChanged = "SwitcherStateChanged";
    public const string MediaRecorderStateChanged = "MediaRecorderStateChanged";
    public const string SignalEssenceChanged = "SignalEssenceChanged";
    public const string AutomationRuleTriggered = "AutomationRuleTriggered";
    public const string PortLabelChanged = "PortLabelChanged";
    public const string IntercomStateChanged = "IntercomStateChanged";
}

public sealed class MonitoringHub : Hub
{
    public Task JoinDeviceGroup(string deviceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        return Groups.AddToGroupAsync(Context.ConnectionId, GetDeviceGroupName(deviceId));
    }

    public Task LeaveDeviceGroup(string deviceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        return Groups.RemoveFromGroupAsync(Context.ConnectionId, GetDeviceGroupName(deviceId));
    }

    public static string GetDeviceGroupName(string deviceId) => $"device:{deviceId}";
}
