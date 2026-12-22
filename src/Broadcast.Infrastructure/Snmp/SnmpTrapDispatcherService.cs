using Broadcast.Contracts;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Broadcast.Infrastructure.Snmp;

public sealed class SnmpTrapDispatcherService(
    ISnmpTrapReceiver receiver,
    IDeviceRegistry deviceRegistry,
    ILogger<SnmpTrapDispatcherService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var trap in receiver.ReceiveAllAsync(stoppingToken).ConfigureAwait(false))
            {
                try
                {
                    var handlers = deviceRegistry.GetDrivers()
                        .OfType<ISnmpTrapHandler>()
                        .Where(h => h is IDeviceDriver d && EndpointsMatchSource(d.Device.Endpoint, trap.SourceIp))
                        .ToArray();

                    if (handlers.Length == 0)
                    {
                        logger.LogDebug(
                            "Ignoring SNMP trap {TrapOid} from unregistered source {SourceIp}.",
                            trap.TrapOid,
                            trap.SourceIp);
                        continue;
                    }

                    foreach (var handler in handlers)
                    {
                        await handler.TryHandleTrapAsync(trap, stoppingToken).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    logger.LogError(
                        ex,
                        "Failed to dispatch SNMP trap {TrapOid} from {SourceIp}.",
                        trap.TrapOid,
                        trap.SourceIp);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
    }

    public static bool EndpointsMatchSource(string? deviceEndpoint, string? sourceIp)
    {
        if (string.IsNullOrWhiteSpace(deviceEndpoint) || string.IsNullOrWhiteSpace(sourceIp))
        {
            return false;
        }

        var host = ExtractHost(deviceEndpoint);
        var normalizedSource = NormalizeLoopback(sourceIp.Trim());
        var normalizedHost = NormalizeLoopback(host);

        return string.Equals(normalizedHost, normalizedSource, StringComparison.OrdinalIgnoreCase);
    }

    private static string ExtractHost(string endpoint)
    {
        var trimmed = endpoint.Trim();
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) && !string.IsNullOrWhiteSpace(uri.Host))
        {
            return uri.Host.Trim('[', ']');
        }

        if (trimmed.StartsWith('['))
        {
            var closeIdx = trimmed.IndexOf(']');
            if (closeIdx > 1)
            {
                return trimmed[1..closeIdx];
            }
        }

        var lastColon = trimmed.LastIndexOf(':');
        if (lastColon > 0 && trimmed.IndexOf(':') == lastColon)
        {
            return trimmed[..lastColon];
        }

        return trimmed;
    }

    private static string NormalizeLoopback(string host) =>
        host.ToLowerInvariant() switch
        {
            "127.0.0.1" or "::1" or "localhost" => "loopback",
            _ => host
        };
}
