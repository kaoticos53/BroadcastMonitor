namespace Broadcast.Core;

public sealed record RouterPort(
    int Index,
    string Label,
    RouterPortDirection Direction,
    string? Level = null,
    bool IsLocked = false,
    RouterLockOwnership LockOwnership = RouterLockOwnership.Unlocked);
