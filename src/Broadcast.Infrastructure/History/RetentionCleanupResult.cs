namespace Broadcast.Infrastructure.History;

public sealed record RetentionCleanupResult(
    int DeletedTelemetrySamples,
    int DeletedAlarmHistoryEntries,
    DateTimeOffset? Cutoff,
    int DeletedAuditLogEntries = 0);
