namespace Broadcast.Core;

public sealed record Alarm(
    string Id,
    string DeviceId,
    string Code,
    AlarmSeverity Severity,
    string Message,
    AlarmState State,
    DateTimeOffset RaisedAt,
    DateTimeOffset? AckedAt = null,
    string? AckedBy = null,
    DateTimeOffset? ClearedAt = null)
{
    public static Alarm Raise(
        string id,
        string deviceId,
        string code,
        AlarmSeverity severity,
        string message,
        DateTimeOffset? raisedAt = null) =>
        new(
            Id: id,
            DeviceId: deviceId,
            Code: code,
            Severity: severity,
            Message: message,
            State: AlarmState.Active,
            RaisedAt: raisedAt ?? DateTimeOffset.UtcNow);

    public Alarm Acknowledge(string? acknowledgedBy = null, DateTimeOffset? ackedAt = null)
    {
        if (State == AlarmState.Cleared)
        {
            throw new InvalidOperationException("Cannot acknowledge a cleared alarm.");
        }

        if (State == AlarmState.Acked)
        {
            throw new InvalidOperationException("Alarm is already acknowledged.");
        }

        return this with
        {
            State = AlarmState.Acked,
            AckedAt = ackedAt ?? DateTimeOffset.UtcNow,
            AckedBy = acknowledgedBy
        };
    }

    public Alarm Clear(DateTimeOffset? clearedAt = null)
    {
        if (State == AlarmState.Cleared)
        {
            throw new InvalidOperationException("Alarm is already cleared.");
        }

        return this with
        {
            State = AlarmState.Cleared,
            ClearedAt = clearedAt ?? DateTimeOffset.UtcNow
        };
    }
}
