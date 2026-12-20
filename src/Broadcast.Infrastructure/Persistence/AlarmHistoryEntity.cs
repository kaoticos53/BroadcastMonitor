using Broadcast.Core;

namespace Broadcast.Infrastructure.Persistence;

public sealed class AlarmHistoryEntity
{
    public long Id { get; set; }
    public string AlarmId { get; set; } = string.Empty;
    public string DeviceId { get; set; } = string.Empty;
    public AlarmSeverity Severity { get; set; } = AlarmSeverity.Unknown;
    public AlarmState State { get; set; } = AlarmState.Active;
    public string Message { get; set; } = string.Empty;
    public DateTimeOffset RaisedAt { get; set; }
    public DateTimeOffset? AckedAt { get; set; }
    public DateTimeOffset? ClearedAt { get; set; }

    public static AlarmHistoryEntity FromDomain(AlarmHistoryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        return new AlarmHistoryEntity
        {
            AlarmId = entry.AlarmId,
            DeviceId = entry.DeviceId,
            Severity = entry.Severity,
            State = entry.State,
            Message = entry.Message,
            RaisedAt = entry.RaisedAt,
            AckedAt = entry.AckedAt,
            ClearedAt = entry.ClearedAt
        };
    }

    public AlarmHistoryEntry ToDomain() => new(
        Id: Id,
        AlarmId: AlarmId,
        DeviceId: DeviceId,
        Severity: Severity,
        State: State,
        Message: Message,
        RaisedAt: RaisedAt,
        AckedAt: AckedAt,
        ClearedAt: ClearedAt);
}
