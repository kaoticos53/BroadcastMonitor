using Broadcast.Core;

namespace Broadcast.Contracts.Persistence;

public interface INotificationChannelRepository
{
    Task<IReadOnlyList<NotificationChannelConfig>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<NotificationChannelConfig?> GetByIdAsync(string id, CancellationToken cancellationToken = default);
    Task UpsertAsync(NotificationChannelConfig channel, CancellationToken cancellationToken = default);
    Task<bool> DeleteAsync(string id, CancellationToken cancellationToken = default);
}
