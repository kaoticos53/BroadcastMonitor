namespace Broadcast.Core;

public sealed record SalvoEntry(
    string DeviceId,
    int DestinationIndex,
    int SourceIndex,
    string Level = "Video");

public sealed record RoutingSalvo(
    string Id,
    string Name,
    IReadOnlyList<SalvoEntry> Entries,
    string? Description = null,
    DateTimeOffset? UpdatedAt = null);

public sealed record SalvoEntryExecutionResult(
    string DeviceId,
    int DestinationIndex,
    int SourceIndex,
    string Level,
    bool Succeeded,
    string? Error = null);

public sealed record SalvoExecutionResult(
    string SalvoId,
    string SalvoName,
    bool AllSucceeded,
    int SucceededCount,
    int FailedCount,
    IReadOnlyList<SalvoEntryExecutionResult> Results,
    DateTimeOffset ExecutedAt);
