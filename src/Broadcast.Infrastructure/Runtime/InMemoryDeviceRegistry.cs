using System.Collections.Concurrent;
using Broadcast.Contracts;

namespace Broadcast.Infrastructure.Runtime;

public sealed class InMemoryDeviceRegistry : IDeviceRegistry
{
    private readonly ConcurrentDictionary<string, IDeviceDriver> _drivers = new(StringComparer.Ordinal);

    public IReadOnlyList<IDeviceDriver> GetDrivers() =>
        _drivers.Values
            .OrderBy(d => d.Device.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(d => d.Device.Id, StringComparer.Ordinal)
            .ToArray();

    public IDeviceDriver? GetDriver(string deviceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        return _drivers.GetValueOrDefault(deviceId);
    }

    public IReadOnlyList<string> GetCapabilities(string deviceId)
    {
        var driver = GetDriver(deviceId);
        return driver is null ? Array.Empty<string>() : ResolveCapabilities(driver);
    }

    public void Register(IDeviceDriver driver)
    {
        ArgumentNullException.ThrowIfNull(driver);
        _drivers[driver.Device.Id] = driver;
    }

    public bool Unregister(string deviceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        return _drivers.TryRemove(deviceId, out _);
    }

    public static IReadOnlyList<string> ResolveCapabilities(IDeviceDriver driver)
    {
        ArgumentNullException.ThrowIfNull(driver);

        var capabilities = new List<string>(3);

        if (driver is ITelemetryProvider)
        {
            capabilities.Add("TelemetryProvider");
        }

        if (driver is IAlarmSource)
        {
            capabilities.Add("AlarmSource");
        }

        if (driver is IRouterControl)
        {
            capabilities.Add("RouterControl");
        }

        if (driver is IRouterLockControl)
        {
            capabilities.Add("RouterLockControl");
        }

        if (driver is IRouterConfigurationControl)
        {
            capabilities.Add("RouterConfigurationControl");
        }

        if (driver is ITallyDisplay)
        {
            capabilities.Add("TallyDisplay");
        }

        if (driver is ISwitcherControl)
        {
            capabilities.Add("SwitcherControl");
        }

        if (driver is IMediaRecorderControl)
        {
            capabilities.Add("MediaRecorderControl");
        }

        if (driver is ISignalSourceProvider)
        {
            capabilities.Add("SignalSourceProvider");
        }

        return capabilities;
    }
}
