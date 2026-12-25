namespace Broadcast.Contracts;

public interface IDeviceRegistry
{
    IReadOnlyList<IDeviceDriver> GetDrivers();
    IDeviceDriver? GetDriver(string deviceId);
    IReadOnlyList<string> GetCapabilities(string deviceId);
    void Register(IDeviceDriver driver);
    bool Unregister(string deviceId);
}
