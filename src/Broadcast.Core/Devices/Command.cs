namespace Broadcast.Core;

public sealed record Command(
    string Id,
    string DeviceId,
    string Action,
    IReadOnlyDictionary<string, object?>? Arguments = null,
    DateTimeOffset? CreatedAt = null);

public sealed record CommandResult(
    string CommandId,
    bool Succeeded,
    string? Message = null,
    DateTimeOffset? CompletedAt = null);
