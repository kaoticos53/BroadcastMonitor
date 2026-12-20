using System.IO.Ports;

namespace Broadcast.Transports;

public record TransportOptions
{
    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(5);
    public TimeSpan ReadTimeout { get; init; } = TimeSpan.FromSeconds(5);
    public TimeSpan WriteTimeout { get; init; } = TimeSpan.FromSeconds(5);
    public ExponentialBackoffOptions ReconnectPolicy { get; init; } = ExponentialBackoffOptions.Default;
}

public sealed record TcpTransportOptions(
    string Host,
    int Port) : TransportOptions;

public sealed record UdpTransportOptions(
    string RemoteHost,
    int RemotePort,
    int LocalPort = 0) : TransportOptions;

public sealed record SerialTransportOptions(
    string PortName,
    int BaudRate = 9600,
    int DataBits = 8,
    Parity Parity = Parity.None,
    StopBits StopBits = StopBits.One) : TransportOptions;

public enum SnmpProtocolVersion
{
    V1 = 1,
    V2c = 2
}

public sealed record SnmpTransportOptions(
    string Host,
    int Port = 161,
    string Community = "public",
    SnmpProtocolVersion Version = SnmpProtocolVersion.V2c) : TransportOptions;

public sealed record HttpRestTransportOptions(
    Uri BaseUri,
    IReadOnlyDictionary<string, string>? DefaultHeaders = null) : TransportOptions
{
    public static HttpRestTransportOptions FromHostPort(
        string host,
        int port,
        string scheme = "http",
        IReadOnlyDictionary<string, string>? defaultHeaders = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        if (port is < 1 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port), port, "Port must be between 1 and 65535.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(scheme);
        var normalizedScheme = scheme.Trim().ToLowerInvariant();
        if (normalizedScheme is not ("http" or "https"))
        {
            throw new ArgumentException($"Unsupported HTTP scheme '{scheme}'. Expected 'http' or 'https'.", nameof(scheme));
        }

        var trimmedHost = host.Trim();
        var builder = new UriBuilder(normalizedScheme, trimmedHost, port);
        return new HttpRestTransportOptions(builder.Uri, defaultHeaders);
    }
}
