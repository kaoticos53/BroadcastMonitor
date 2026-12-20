using Broadcast.Core;

namespace Broadcast.Infrastructure.Persistence;

public sealed class AlarmEntity
{
    public string Id { get; set; } = string.Empty;
    public string DeviceId { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public AlarmSeverity Severity { get; set; } = AlarmSeverity.Unknown;
    public string Message { get; set; } = string.Empty;
    public AlarmState State { get; set; } = AlarmState.Active;
    public DateTimeOffset RaisedAt { get; set; }
    public DateTimeOffset? AckedAt { get; set; }
    public string? AckedBy { get; set; }
    public DateTimeOffset? ClearedAt { get; set; }

    public static AlarmEntity FromDomain(Alarm alarm)
    {
        ArgumentNullException.ThrowIfNull(alarm);

        return new AlarmEntity
        {
            Id = alarm.Id,
            DeviceId = alarm.DeviceId,
            Code = alarm.Code,
            Severity = alarm.Severity,
            Message = alarm.Message,
            State = alarm.State,
            RaisedAt = alarm.RaisedAt,
            AckedAt = alarm.AckedAt,
            AckedBy = alarm.AckedBy,
            ClearedAt = alarm.ClearedAt
        };
    }

    public void UpdateFromDomain(Alarm alarm)
    {
        ArgumentNullException.ThrowIfNull(alarm);

        DeviceId = alarm.DeviceId;
        Code = alarm.Code;
        Severity = alarm.Severity;
        Message = alarm.Message;
        State = alarm.State;
        RaisedAt = alarm.RaisedAt;
        AckedAt = alarm.AckedAt;
        AckedBy = alarm.AckedBy;
        ClearedAt = alarm.ClearedAt;
    }

    public Alarm ToDomain() => new(
        Id: Id,
        DeviceId: DeviceId,
        Code: Code,
        Severity: Severity,
        Message: Message,
        State: State,
        RaisedAt: RaisedAt,
        AckedAt: AckedAt,
        AckedBy: AckedBy,
        ClearedAt: ClearedAt);
}
