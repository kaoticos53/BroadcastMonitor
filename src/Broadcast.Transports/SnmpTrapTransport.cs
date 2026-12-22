using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using Broadcast.Contracts;
using Lextm.SharpSnmpLib;
using Lextm.SharpSnmpLib.Messaging;
using Lextm.SharpSnmpLib.Security;

namespace Broadcast.Transports;

public sealed record SnmpTrapTransportOptions(
    int Port = 162,
    string BindAddress = "0.0.0.0",
    IReadOnlyCollection<string>? AllowedCommunities = null);

public sealed class SnmpTrapTransport : ISnmpTrapReceiver
{
    private readonly UdpClient _udpClient;
    private readonly HashSet<string>? _allowedCommunities;
    private readonly TimeProvider _timeProvider;
    private int _disposed;

    public SnmpTrapTransport(SnmpTrapTransportOptions options, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.Port is < 0 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Port must be between 0 and 65535.");
        }

        if (!IPAddress.TryParse(options.BindAddress, out var bindIp))
        {
            throw new ArgumentException($"Invalid bind address '{options.BindAddress}'.", nameof(options));
        }

        _timeProvider = timeProvider ?? TimeProvider.System;
        _allowedCommunities = options.AllowedCommunities is { Count: > 0 }
            ? new HashSet<string>(options.AllowedCommunities, StringComparer.Ordinal)
            : null;

        _udpClient = new UdpClient(new IPEndPoint(bindIp, options.Port));
        BoundPort = ((IPEndPoint)_udpClient.Client.LocalEndPoint!).Port;
    }

    public int BoundPort { get; }

    public async IAsyncEnumerable<RawSnmpTrapMessage> ReceiveAllAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var registry = new UserRegistry();

        while (!cancellationToken.IsCancellationRequested && Volatile.Read(ref _disposed) == 0)
        {
            UdpReceiveResult result;
            try
            {
                result = await _udpClient.ReceiveAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                yield break;
            }
            catch (ObjectDisposedException)
            {
                yield break;
            }
            catch (SocketException)
            {
                if (cancellationToken.IsCancellationRequested || Volatile.Read(ref _disposed) == 1)
                {
                    yield break;
                }

                continue;
            }

            IList<ISnmpMessage> messages;
            try
            {
                messages = MessageFactory.ParseMessages(result.Buffer, registry);
            }
            catch
            {
                // Ignore malformed datagrams.
                continue;
            }

            var receivedAt = _timeProvider.GetUtcNow();
            foreach (var message in messages)
            {
                if (message is not TrapV2Message trap)
                {
                    continue;
                }

                var community = trap.Community()?.ToString() ?? string.Empty;
                if (_allowedCommunities is not null && !_allowedCommunities.Contains(community))
                {
                    continue;
                }

                var variables = trap.Variables()
                    .Select(v => new SnmpVariable(
                        Oid: v.Id.ToString(),
                        TypeName: v.Data.TypeCode.ToString(),
                        Value: ExtractPrimitiveValue(v.Data)))
                    .ToArray();

                yield return new RawSnmpTrapMessage(
                    SourceIp: result.RemoteEndPoint.Address.ToString(),
                    SourcePort: result.RemoteEndPoint.Port,
                    Community: community,
                    TrapOid: trap.Enterprise.ToString(),
                    TimeTicks: trap.TimeStamp,
                    Variables: variables,
                    ReceivedAt: receivedAt);
            }
        }
    }

    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _udpClient.Dispose();
        }

        return ValueTask.CompletedTask;
    }

    private static object? ExtractPrimitiveValue(ISnmpData data) => data switch
    {
        Integer32 i => i.ToInt32(),
        Counter32 c => c.ToUInt32(),
        Counter64 c64 => c64.ToUInt64(),
        Gauge32 g => g.ToUInt32(),
        TimeTicks t => t.ToUInt32(),
        OctetString s => s.ToString(),
        ObjectIdentifier oid => oid.ToString(),
        IP ip => ip.ToString(),
        Null => null,
        NoSuchObject => null,
        NoSuchInstance => null,
        EndOfMibView => null,
        _ => data.ToString()
    };
}
