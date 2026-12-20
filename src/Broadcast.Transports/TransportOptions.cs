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
