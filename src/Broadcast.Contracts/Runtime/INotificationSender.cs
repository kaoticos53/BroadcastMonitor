using Broadcast.Core;

namespace Broadcast.Contracts;

public interface INotificationSender
{
    Task<NotificationDeliveryResult> SendAsync(
        NotificationChannelConfig channel,
        NotificationMessage message,
        CancellationToken cancellationToken = default);
}
