using Broadcast.Core;

namespace Broadcast.Contracts.Persistence;

public interface IAlarmRepository
{
    Task<IReadOnlyList<Alarm>> GetAllAsync(
        string? deviceId = null,
        AlarmState? state = null,
        CancellationToken cancellationToken = default);

    Task<Alarm?> GetByIdAsync(string alarmId, CancellationToken cancellationToken = default);
    Task UpsertAsync(Alarm alarm, CancellationToken cancellationToken = default);
}
