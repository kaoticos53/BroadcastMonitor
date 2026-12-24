using Broadcast.Core;

namespace Broadcast.Contracts;

public interface IDriverFactory
{
    IReadOnlyCollection<string> SupportedDriverTypes { get; }
    IDeviceDriver Create(DeviceConfiguration configuration);
    IDeviceDriver? CreateAuxiliarySnmpDriver(DeviceConfiguration configuration) => null;
}
