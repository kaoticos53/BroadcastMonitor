using System.Net;
using System.Net.Sockets;
using System.Text;
using Broadcast.Core;
using Broadcast.Transports;

namespace Broadcast.Tests;

public sealed class TransportTests
{
    [Fact]
    public async Task TcpTransport_SendsReceivesAndTimesOut_AgainstLoopbackListener()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var serverTask = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            await using var stream = client.GetStream();
            var buf = new byte[64];
            var read = await stream.ReadAsync(buf);
            await stream.WriteAsync(buf.AsMemory(0, read));
            // Keep socket open without sending more bytes to trigger read timeout.
            await Task.Delay(TimeSpan.FromMilliseconds(400));
        });

        var options = new TcpTransportOptions("127.0.0.1", port)
        {
            ConnectTimeout = TimeSpan.FromSeconds(2),
            ReadTimeout = TimeSpan.FromMilliseconds(100),
            WriteTimeout = TimeSpan.FromSeconds(2),
            ReconnectPolicy = new ExponentialBackoffOptions(
                TimeSpan.FromMilliseconds(20),
                TimeSpan.FromMilliseconds(100),
                MaxAttempts: 2)
        };

        var states = new List<ConnectionState>();
        await using var transport = new TcpTransport(options);
        transport.StateChanged += (_, s) => states.Add(s);

        Assert.Equal(ConnectionState.Disconnected, transport.State);

        await transport.ConnectAsync();
        Assert.Equal(ConnectionState.Connected, transport.State);

        var payload = Encoding.UTF8.GetBytes("PING:\n\n");
        await transport.SendAsync(payload);

        var receiveBuffer = new byte[64];
        var bytesRead = await transport.ReceiveAsync(receiveBuffer);
        Assert.Equal("PING:\n\n", Encoding.UTF8.GetString(receiveBuffer, 0, bytesRead));

        await Assert.ThrowsAsync<TimeoutException>(async () => await transport.ReceiveAsync(receiveBuffer));

        await transport.DisconnectAsync();
        Assert.Equal(ConnectionState.Disconnected, transport.State);
        Assert.Contains(ConnectionState.Connecting, states);
        Assert.Contains(ConnectionState.Connected, states);
        Assert.Contains(ConnectionState.Disconnected, states);

        await serverTask;
    }

    [Fact]
    public async Task UdpTransport_SendsReceivesAndTimesOut_AgainstLoopbackSocket()
    {
        using var server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var serverPort = ((IPEndPoint)server.Client.LocalEndPoint!).Port;

        var serverTask = Task.Run(async () =>
        {
            var received = await server.ReceiveAsync();
            await server.SendAsync(received.Buffer, received.RemoteEndPoint);
        });

        var options = new UdpTransportOptions("127.0.0.1", serverPort)
        {
            ReadTimeout = TimeSpan.FromMilliseconds(120),
            WriteTimeout = TimeSpan.FromSeconds(2)
        };

        await using var transport = new UdpTransport(options);
        await transport.ConnectAsync();
        Assert.Equal(ConnectionState.Connected, transport.State);

        var payload = Encoding.UTF8.GetBytes("HELLO");
        await transport.SendAsync(payload);

        var buffer = new byte[64];
        var receivedCount = await transport.ReceiveAsync(buffer);
        Assert.Equal("HELLO", Encoding.UTF8.GetString(buffer, 0, receivedCount));

        await Assert.ThrowsAsync<TimeoutException>(async () => await transport.ReceiveAsync(buffer));

        await serverTask;
    }

    [Fact]
    public async Task UdpTransport_ListensOnConfiguredLocalPort_FromAnySenderPort()
    {
        var options = new UdpTransportOptions("127.0.0.1", 40001, LocalPort: 0)
        {
            ReadTimeout = TimeSpan.FromSeconds(2),
            WriteTimeout = TimeSpan.FromSeconds(2)
        };

        await using var transport = new UdpTransport(options);
        await transport.ConnectAsync();
        Assert.NotNull(transport.BoundLocalPort);
        Assert.True(transport.BoundLocalPort > 0);

        using var sender = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var payload = Encoding.ASCII.GetBytes("TSL-LISTEN");
        await sender.SendAsync(payload, new IPEndPoint(IPAddress.Loopback, transport.BoundLocalPort!.Value));

        var buffer = new byte[64];
        var count = await transport.ReceiveAsync(buffer);
        Assert.Equal("TSL-LISTEN", Encoding.ASCII.GetString(buffer, 0, count));
    }

    [Fact]
    public async Task SerialTransport_ValidatesOptionsAndStartsDisconnected()
    {
        Assert.Throws<ArgumentException>(() => new SerialTransport(new SerialTransportOptions("")));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SerialTransport(new SerialTransportOptions("COM1", BaudRate: 0)));

        var options = new SerialTransportOptions("NON_EXISTENT_PORT_XYZ")
        {
            ReconnectPolicy = new ExponentialBackoffOptions(
                TimeSpan.FromMilliseconds(5),
                TimeSpan.FromMilliseconds(10),
                MaxAttempts: 1)
        };

        await using var transport = new SerialTransport(options);
        Assert.Equal(ConnectionState.Disconnected, transport.State);

        await Assert.ThrowsAnyAsync<Exception>(() => transport.ConnectAsync());
        Assert.Equal(ConnectionState.Faulted, transport.State);
    }

    [Fact]
    public async Task SnmpTransport_ValidatesOptions_AndExchangesLoopbackDatagram()
    {
        Assert.Throws<ArgumentException>(() => new SnmpTransport(new SnmpTransportOptions("")));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SnmpTransport(new SnmpTransportOptions("127.0.0.1", Port: 0)));
        Assert.Throws<ArgumentException>(() => new SnmpTransport(new SnmpTransportOptions("127.0.0.1", Community: "")));

        using var loopbackAgent = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var agentPort = ((IPEndPoint)loopbackAgent.Client.LocalEndPoint!).Port;

        var agentTask = Task.Run(async () =>
        {
            var received = await loopbackAgent.ReceiveAsync();
            await loopbackAgent.SendAsync(received.Buffer, received.RemoteEndPoint);
        });

        var options = new SnmpTransportOptions("127.0.0.1", agentPort, "public", SnmpProtocolVersion.V2c)
        {
            ReadTimeout = TimeSpan.FromMilliseconds(200),
            WriteTimeout = TimeSpan.FromSeconds(2)
        };

        await using var transport = new SnmpTransport(options);
        Assert.Equal(ConnectionState.Disconnected, transport.State);

        await transport.ConnectAsync();
        Assert.Equal(ConnectionState.Connected, transport.State);

        var bytes = new byte[] { 0x30, 0x05, 0x02, 0x01, 0x01 };
        await transport.SendAsync(bytes);

        var buffer = new byte[32];
        var read = await transport.ReceiveAsync(buffer);
        Assert.Equal(bytes, buffer[..read]);

        await transport.DisconnectAsync();
        Assert.Equal(ConnectionState.Disconnected, transport.State);

        await agentTask;
    }
}
