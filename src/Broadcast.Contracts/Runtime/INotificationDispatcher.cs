using Broadcast.Core;

namespace Broadcast.Contracts;

public interface INotificationDispatcher
{
    Task<NotificationDeliveryResult> SendTestAsync(
        string channelId,
        CancellationToken cancellationToken = default);
}
