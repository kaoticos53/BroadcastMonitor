namespace Broadcast.Core;

public sealed record AlarmHistoryEntry(
    long Id,
    string AlarmId,
    string DeviceId,
    AlarmSeverity Severity,
    AlarmState State,
    string Message,
    DateTimeOffset RaisedAt,
    DateTimeOffset? AckedAt = null,
    DateTimeOffset? ClearedAt = null);
