using System.Text;
using Broadcast.Contracts;
using Broadcast.Core;
using Broadcast.Transports;

namespace Broadcast.Infrastructure.Notifications;

public sealed class DefaultNotificationSender(
    Func<Uri, IHttpRestTransport>? httpTransportFactory = null,
    Func<string, int, ITransport>? udpTransportFactory = null,
    TimeProvider? timeProvider = null) : INotificationSender
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public async Task<NotificationDeliveryResult> SendAsync(
        NotificationChannelConfig channel,
        NotificationMessage message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(message);

        var now = _timeProvider.GetUtcNow();
        var masked = NotificationSecretMasker.MaskTarget(channel.Kind, channel.TargetUrlOrHost);

        try
        {
            if (channel.Kind == NotificationChannelKind.SyslogUdp)
            {
                var port = channel.Port is > 0 ? channel.Port.Value : 514;
                var line = NotificationPayloadFormatter.FormatSyslogRfc5424(message);
                var bytes = Encoding.UTF8.GetBytes(line);

                await using var udp = udpTransportFactory is not null
                    ? udpTransportFactory(channel.TargetUrlOrHost, port)
                    : new UdpTransport(new UdpTransportOptions(channel.TargetUrlOrHost, port), _timeProvider);

                await udp.ConnectAsync(cancellationToken).ConfigureAwait(false);
                await udp.SendAsync(bytes, cancellationToken).ConfigureAwait(false);
                return new NotificationDeliveryResult(channel.Id, true, $"Syslog UDP sent to {masked}:{port}.", now);
            }

            if (!Uri.TryCreate(channel.TargetUrlOrHost, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                return new NotificationDeliveryResult(channel.Id, false, $"Invalid webhook URL ({masked}).", now);
            }

            var baseUri = new Uri(uri.GetLeftPart(UriPartial.Authority));
            var relativeTarget = string.IsNullOrEmpty(uri.PathAndQuery) ? "/" : uri.PathAndQuery;
            var payload = NotificationPayloadFormatter.FormatHttpPayload(channel.Kind, message);

            await using var http = httpTransportFactory is not null
                ? httpTransportFactory(baseUri)
                : new HttpRestTransport(new HttpRestTransportOptions(baseUri), timeProvider: _timeProvider);

            var response = await http.PostAsync(relativeTarget, payload, "application/json", headers: null, cancellationToken)
                .ConfigureAwait(false);

            return response.IsSuccessStatusCode
                ? new NotificationDeliveryResult(channel.Id, true, $"Delivered HTTP {response.StatusCode} to {masked}.", now)
                : new NotificationDeliveryResult(channel.Id, false, $"Webhook returned HTTP {response.StatusCode} from {masked}.", now);
        }
        catch (Exception ex)
        {
            return new NotificationDeliveryResult(channel.Id, false, $"Delivery failed to {masked}: {ex.Message}", now);
        }
    }
}
