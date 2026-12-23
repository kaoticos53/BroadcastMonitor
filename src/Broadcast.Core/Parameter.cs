namespace Broadcast.Core;

public sealed record Parameter(
    string DeviceId,
    string Id,
    string Name,
    object? Value,
    DateTimeOffset Timestamp,
    string? Unit = null,
    bool IsValid = true,
    int? PortIndex = null,
    RouterPortDirection? PortDirection = null,
    string? Category = null);
