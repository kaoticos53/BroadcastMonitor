using Broadcast.Core;

namespace Broadcast.Contracts;

public interface IAlarmSource
{
    Task<IReadOnlyList<Alarm>> GetActiveAlarmsAsync(CancellationToken cancellationToken = default);
    Task<Alarm> AcknowledgeAlarmAsync(string alarmId, string? acknowledgedBy = null, CancellationToken cancellationToken = default);
}
