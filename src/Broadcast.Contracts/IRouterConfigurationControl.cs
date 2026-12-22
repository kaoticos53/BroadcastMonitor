using Broadcast.Core;

namespace Broadcast.Contracts;

public interface IRouterConfigurationControl
{
    Task<RouterConfigurationSnapshot> GetConfigurationAsync(CancellationToken cancellationToken = default);
    Task SetPortLabelAsync(RouterPortDirection direction, int index, string label, string level = "Video", CancellationToken cancellationToken = default);
    Task<RouterConfigurationSnapshot> SetTakeModeAsync(bool enabled, int? outputIndex = null, CancellationToken cancellationToken = default);
    Task<RouterConfigurationSnapshot> SetSerialPortDirectionAsync(int portIndex, SerialPortDirection direction, CancellationToken cancellationToken = default);
}
