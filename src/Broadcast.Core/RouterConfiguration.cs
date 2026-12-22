namespace Broadcast.Core;

public enum RouterLockOwnership
{
    Unlocked = 0,
    Owned = 1,
    LockedByOther = 2
}

public enum SerialPortDirection
{
    Control = 0,
    Slave = 1,
    Auto = 2
}

public enum PortHardwareStatus
{
    Unknown = 0,
    Bnc = 1,
    Optical = 2,
    None = 3
}

public sealed record RouterConfigurationSnapshot(
    string DeviceId,
    string? ModelName,
    string? FriendlyName,
    string? ProtocolVersion,
    bool TakeMode,
    IReadOnlyDictionary<int, bool> OutputTakeModes,
    IReadOnlyDictionary<int, PortHardwareStatus> VideoInputStatuses,
    IReadOnlyDictionary<int, PortHardwareStatus> VideoOutputStatuses,
    IReadOnlyDictionary<int, SerialPortDirection> SerialPortDirections,
    IReadOnlyDictionary<int, RouterLockOwnership> VideoOutputLocks,
    IReadOnlyDictionary<int, RouterLockOwnership> MonitoringOutputLocks,
    IReadOnlyDictionary<int, RouterLockOwnership> SerialPortLocks,
    bool InitialDumpCompleted,
    DateTimeOffset UpdatedAt);
