namespace Broadcast.Core;

public sealed record Crosspoint(
    string DeviceId,
    int DestinationIndex,
    int SourceIndex,
    string Level = "Video",
    bool IsLocked = false,
    DateTimeOffset? UpdatedAt = null,
    RouterLockOwnership LockOwnership = RouterLockOwnership.Unlocked);
