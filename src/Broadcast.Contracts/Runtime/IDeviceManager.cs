using Broadcast.Core;

namespace Broadcast.Contracts;

public interface IDeviceManager
{
    IReadOnlyCollection<string> GetSupportedDriverTypes();

    Task<DeviceConfiguration> UpsertAndApplyAsync(
        DeviceConfiguration configuration,
        CancellationToken cancellationToken = default);

    Task<DeviceConfiguration?> SwitchModeAsync(
        string deviceId,
        DeviceOperationMode targetMode,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteAndStopAsync(
        string deviceId,
        CancellationToken cancellationToken = default);
}
