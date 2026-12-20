using System.Net;
using System.Net.Sockets;
using Broadcast.Contracts;
using Broadcast.Core;
using Lextm.SharpSnmpLib;
using Lextm.SharpSnmpLib.Messaging;

namespace Broadcast.Transports;

public sealed class SnmpTransport : TransportBase, ISnmpTransport
{
    private readonly SnmpTransportOptions _options;
    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);
    private IPEndPoint? _endpoint;
    private UdpClient? _udpClient;

    public SnmpTransport(SnmpTransportOptions options, TimeProvider? timeProvider = null)
        : base(options, timeProvider)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Host);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Community);
        if (options.Port is < 1 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Port must be between 1 and 65535.");
        }

        _options = options;
    }

    public override async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        await _lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            CleanupResources();

            await BackoffPolicy.ExecuteWithRetryAsync(
                connectAction: async ct =>
                {
                    using var timeoutCts = CreateTimeoutTokenSource(_options.ConnectTimeout, ct);
                    try
                    {
                        var address = await ResolveAddressAsync(_options.Host, timeoutCts.Token).ConfigureAwait(false);
                        var endpoint = new IPEndPoint(address, _options.Port);
                        var udpClient = new UdpClient(endpoint.AddressFamily);
                        udpClient.Connect(endpoint);

                        _endpoint = endpoint;
                        _udpClient = udpClient;
                    }
                    catch (OperationCanceledException ex) when (!ct.IsCancellationRequested && timeoutCts.IsCancellationRequested)
                    {
                        throw new System.TimeoutException($"SNMP endpoint resolution for {_options.Host}:{_options.Port} timed out after {_options.ConnectTimeout}.", ex);
                    }
                },
                onStateChanged: SetState,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public override async Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        await _lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            CleanupResources();
            SetState(ConnectionState.Disconnected);
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public override async ValueTask SendAsync(ReadOnlyMemory<byte> payload, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        EnsureConnected();

        var client = _udpClient ?? throw new InvalidOperationException("SNMP UDP socket is not initialized.");
        using var timeoutCts = CreateTimeoutTokenSource(_options.WriteTimeout, cancellationToken);

        try
        {
            await client.SendAsync(payload, timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested && timeoutCts.IsCancellationRequested)
        {
            throw new System.TimeoutException($"SNMP write timed out after {_options.WriteTimeout}.", ex);
        }
        catch (SocketException)
        {
            SetState(ConnectionState.Faulted);
            throw;
        }
    }

    public override async ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        EnsureConnected();

        var client = _udpClient ?? throw new InvalidOperationException("SNMP UDP socket is not initialized.");
        using var timeoutCts = CreateTimeoutTokenSource(_options.ReadTimeout, cancellationToken);

        try
        {
            var result = await client.ReceiveAsync(timeoutCts.Token).ConfigureAwait(false);
            if (buffer.Length < result.Buffer.Length)
            {
                throw new ArgumentException(
                    $"Receive buffer length ({buffer.Length}) is smaller than SNMP datagram length ({result.Buffer.Length}).",
                    nameof(buffer));
            }

            result.Buffer.CopyTo(buffer);
            return result.Buffer.Length;
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested && timeoutCts.IsCancellationRequested)
        {
            throw new System.TimeoutException($"SNMP read timed out after {_options.ReadTimeout}.", ex);
        }
        catch (SocketException)
        {
            SetState(ConnectionState.Faulted);
            throw;
        }
    }

    public async Task<IReadOnlyList<SnmpVariable>> GetAsync(
        IReadOnlyList<string> oids,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        EnsureConnected();
        ArgumentNullException.ThrowIfNull(oids);

        if (oids.Count == 0)
        {
            return Array.Empty<SnmpVariable>();
        }

        var endpoint = _endpoint ?? throw new InvalidOperationException("SNMP endpoint is not resolved.");
        var version = ToVersionCode(_options.Version);
        var community = new OctetString(_options.Community);
        var variables = oids.Select(oid => new Variable(new ObjectIdentifier(oid))).ToList();

        using var timeoutCts = CreateTimeoutTokenSource(_options.ReadTimeout, cancellationToken);

        try
        {
            var results = await Messenger.GetAsync(version, endpoint, community, variables, timeoutCts.Token)
                .ConfigureAwait(false);

            return results
                .Select(MapVariable)
                .ToArray();
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested && timeoutCts.IsCancellationRequested)
        {
            throw new System.TimeoutException($"SNMP GET timed out after {_options.ReadTimeout}.", ex);
        }
        catch (SocketException)
        {
            SetState(ConnectionState.Faulted);
            throw;
        }
    }

    public async Task<IReadOnlyList<SnmpVariable>> WalkAsync(
        string rootOid,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        EnsureConnected();
        ArgumentException.ThrowIfNullOrWhiteSpace(rootOid);

        var endpoint = _endpoint ?? throw new InvalidOperationException("SNMP endpoint is not resolved.");
        var version = ToVersionCode(_options.Version);
        var community = new OctetString(_options.Community);
        var results = new List<Variable>();

        using var timeoutCts = CreateTimeoutTokenSource(_options.ReadTimeout, cancellationToken);

        try
        {
            await Messenger.WalkAsync(
                    version,
                    endpoint,
                    community,
                    new ObjectIdentifier(rootOid),
                    results,
                    WalkMode.WithinSubtree,
                    timeoutCts.Token)
                .ConfigureAwait(false);

            return results
                .Select(MapVariable)
                .ToArray();
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested && timeoutCts.IsCancellationRequested)
        {
            throw new System.TimeoutException($"SNMP WALK timed out after {_options.ReadTimeout}.", ex);
        }
        catch (SocketException)
        {
            SetState(ConnectionState.Faulted);
            throw;
        }
    }

    protected override async ValueTask DisposeCoreAsync()
    {
        await _lifecycleLock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            CleanupResources();
        }
        finally
        {
            _lifecycleLock.Release();
            _lifecycleLock.Dispose();
        }
    }

    private void CleanupResources()
    {
        _udpClient?.Dispose();
        _udpClient = null;
        _endpoint = null;
    }

    private static async Task<IPAddress> ResolveAddressAsync(string host, CancellationToken cancellationToken)
    {
        if (IPAddress.TryParse(host, out var parsed))
        {
            return parsed;
        }

        var addresses = await Dns.GetHostAddressesAsync(host, cancellationToken).ConfigureAwait(false);
        if (addresses.Length == 0)
        {
            throw new SocketException((int)SocketError.HostNotFound);
        }

        return addresses[0];
    }

    private static VersionCode ToVersionCode(SnmpProtocolVersion version) => version switch
    {
        SnmpProtocolVersion.V1 => VersionCode.V1,
        SnmpProtocolVersion.V2c => VersionCode.V2,
        _ => throw new ArgumentOutOfRangeException(nameof(version), version, null)
    };

    private static SnmpVariable MapVariable(Variable variable)
    {
        var value = ExtractPrimitiveValue(variable.Data);
        return new SnmpVariable(
            Oid: variable.Id.ToString(),
            TypeName: variable.Data.TypeCode.ToString(),
            Value: value);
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
