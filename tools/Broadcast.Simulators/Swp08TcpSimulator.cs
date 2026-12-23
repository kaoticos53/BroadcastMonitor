using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Broadcast.Protocols.Swp08;
using Broadcast.Simulators.Profiles;

namespace Broadcast.Simulators;

public sealed class Swp08TcpSimulator : IAsyncDisposable
{
    private readonly IPAddress _bindAddress;
    private readonly int _inputCount;
    private readonly int _outputCount;
    private readonly HashSet<int> _protectedDestinations;
    private readonly Swp08Codec _codec = new();

    private readonly object _stateLock = new();
    private readonly Dictionary<(byte Matrix, byte Level, int Destination), int> _routing = new();
    private readonly ConcurrentDictionary<Guid, ClientSession> _clients = new();

    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);
    private int _boundPort;
    private TcpListener? _listener;
    private CancellationTokenSource? _acceptCts;
    private Task? _acceptTask;
    private int _disposed;

    public Swp08TcpSimulator(
        int port = Swp08Constants.DefaultPort,
        int inputCount = 16,
        int outputCount = 16,
        IPAddress? bindAddress = null)
        : this(
            new Swp08ProfileOptions { InputCount = inputCount, OutputCount = outputCount },
            port,
            bindAddress)
    {
    }

    public Swp08TcpSimulator(
        Swp08ProfileOptions options,
        int port = Swp08Constants.DefaultPort,
        IPAddress? bindAddress = null,
        FaultInjectionOptions? faults = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (port is < 0 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port), "Port must be between 0 and 65535.");
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.InputCount);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.OutputCount);

        _boundPort = port;
        Faults = new FaultInjector(faults);
        _inputCount = options.InputCount;
        _outputCount = options.OutputCount;
        _protectedDestinations = options.ProtectedDestinations is not null
            ? new HashSet<int>(options.ProtectedDestinations)
            : [];
        _bindAddress = bindAddress ?? IPAddress.Loopback;

        var matrices = options.Matrices is { Count: > 0 } ? options.Matrices : [0];
        var levels = options.Levels is { Count: > 0 } ? options.Levels : [0];

        foreach (var matrix in matrices)
        {
            foreach (var level in levels)
            {
                for (var i = 0; i < _outputCount; i++)
                {
                    _routing[(matrix, level, i)] = i % _inputCount;
                }
            }
        }
    }

    public FaultInjector Faults { get; }

    public ProtocolWireLog WireLog { get; } = new();

    public IPAddress BindAddress => _bindAddress;

    public int Port => Volatile.Read(ref _boundPort);

    public bool IsListening => _listener is not null;

    public int ConnectedClientCount => _clients.Count;

    public object GetStateSnapshot()
    {
        lock (_stateLock)
        {
            return new
            {
                protocol = "Swp08",
                inputCount = _inputCount,
                outputCount = _outputCount,
                protectedDestinations = _protectedDestinations.OrderBy(x => x).ToArray(),
                routing = _routing
                    .OrderBy(kvp => kvp.Key.Matrix)
                    .ThenBy(kvp => kvp.Key.Level)
                    .ThenBy(kvp => kvp.Key.Destination)
                    .Select(kvp => new
                    {
                        matrix = kvp.Key.Matrix,
                        level = kvp.Key.Level,
                        destination = kvp.Key.Destination,
                        source = kvp.Value
                    })
                    .ToArray(),
                clients = _clients.Values.Select(c => new { id = c.Id.ToString("N")[..8], remote = c.RemoteEndPoint }).ToArray(),
                faults = Faults.GetSnapshot()
            };
        }
    }

    public async Task FrontPanelRouteAsync(byte matrix, byte level, int destination, int source, CancellationToken cancellationToken = default)
    {
        if (destination < 0 || destination >= _outputCount)
        {
            throw new ArgumentOutOfRangeException(nameof(destination), $"Destination must be between 0 and {_outputCount - 1}.");
        }

        if (source < 0 || source >= _inputCount)
        {
            throw new ArgumentOutOfRangeException(nameof(source), $"Source must be between 0 and {_inputCount - 1}.");
        }

        lock (_stateLock)
        {
            _routing[(matrix, level, destination)] = source;
        }

        WireLog.Record("SYS", "front-panel", $"Front-panel route M{matrix}/L{level} OUT {destination + 1} <- IN {source + 1}");
        var tallyBytes = _codec.Encode(new Swp08CrosspointTallyMessage(matrix, level, destination, source));
        await BroadcastAsync(tallyBytes, cancellationToken).ConfigureAwait(false);
    }

    public IReadOnlyDictionary<(byte Matrix, byte Level, int Destination), int> GetRoutingSnapshot()
    {
        lock (_stateLock)
        {
            return new Dictionary<(byte Matrix, byte Level, int Destination), int>(_routing);
        }
    }

    public async Task StartListeningAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);

        await _lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
            if (_listener is not null)
            {
                return;
            }

            var listener = new TcpListener(_bindAddress, _boundPort);
            listener.Start();
            _boundPort = ((IPEndPoint)listener.LocalEndpoint).Port;
            _listener = listener;
            _acceptCts = new CancellationTokenSource();
            _acceptTask = AcceptLoopAsync(listener, _acceptCts.Token);
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public async Task StopListeningAndDropClientsAsync(CancellationToken cancellationToken = default)
    {
        await _lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await StopInternalAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await _lifecycleLock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            await StopInternalAsync(CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _lifecycleLock.Release();
            _lifecycleLock.Dispose();
        }
    }

    private async Task StopInternalAsync(CancellationToken cancellationToken)
    {
        var acceptCts = _acceptCts;
        var acceptTask = _acceptTask;
        var listener = _listener;

        _acceptCts = null;
        _acceptTask = null;
        _listener = null;

        if (acceptCts is not null)
        {
            await acceptCts.CancelAsync().ConfigureAwait(false);
        }

        listener?.Stop();

        foreach (var (id, session) in _clients)
        {
            if (_clients.TryRemove(id, out _))
            {
                await session.DisposeAsync().ConfigureAwait(false);
            }
        }

        if (acceptTask is not null)
        {
            try
            {
                await acceptTask.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected on stop.
            }
        }

        acceptCts?.Dispose();
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (SocketException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            var session = new ClientSession(client, Faults);
            _clients[session.Id] = session;
            _ = HandleClientAsync(session, cancellationToken);
        }
    }

    private async Task HandleClientAsync(ClientSession session, CancellationToken cancellationToken)
    {
        var codec = new Swp08Codec();
        var buffer = new byte[4096];

        try
        {
            await SendInitialTalliesAsync(session, cancellationToken).ConfigureAwait(false);

            while (!cancellationToken.IsCancellationRequested)
            {
                var read = await session.Stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                var messages = codec.Feed(buffer.AsSpan(0, read));
                foreach (var message in messages)
                {
                    await ProcessClientMessageAsync(session, message, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on stop.
        }
        catch (IOException)
        {
            // Client disconnected.
        }
        catch (SocketException)
        {
            // Client disconnected.
        }
        catch (ObjectDisposedException)
        {
            // Session disposed.
        }
        finally
        {
            if (_clients.TryRemove(session.Id, out _))
            {
                await session.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private async Task SendInitialTalliesAsync(ClientSession session, CancellationToken cancellationToken)
    {
        Swp08CrosspointTallyMessage[] tallies;
        lock (_stateLock)
        {
            tallies = _routing
                .OrderBy(kvp => kvp.Key.Matrix)
                .ThenBy(kvp => kvp.Key.Level)
                .ThenBy(kvp => kvp.Key.Destination)
                .Select(kvp => new Swp08CrosspointTallyMessage(kvp.Key.Matrix, kvp.Key.Level, kvp.Key.Destination, kvp.Value))
                .ToArray();
        }

        foreach (var tally in tallies)
        {
            await session.SendAsync(_codec.Encode(tally), cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task ProcessClientMessageAsync(
        ClientSession session,
        Swp08Message message,
        CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        if (message is not Swp08CrosspointConnectMessage connect)
        {
            WireLog.Record("RX", session.RemoteEndPoint, message.GetType().Name);
            await Faults.ApplyResponseDelayAsync(cancellationToken).ConfigureAwait(false);
            if (Faults.TimeoutNoAck)
            {
                WireLog.Record("FAULT", session.RemoteEndPoint, "Timeout (no ACK) suppressed reply", latencyMs: sw.Elapsed.TotalMilliseconds);
                return;
            }
            var ackBytesOnly = _codec.Encode(new Swp08AckMessage());
            await session.SendAsync(ackBytesOnly, cancellationToken).ConfigureAwait(false);
            WireLog.Record("TX", session.RemoteEndPoint, "ACK", ProtocolWireLog.FormatHexPreview(ackBytesOnly.Span), sw.Elapsed.TotalMilliseconds);
            return;
        }

        var summary = $"XPT CONNECT M{connect.Matrix}/L{connect.Level} OUT {connect.Destination + 1} <- IN {connect.Source + 1}";
        WireLog.Record("RX", session.RemoteEndPoint, summary, ProtocolWireLog.FormatHexPreview(_codec.Encode(connect).Span));

        await Faults.ApplyResponseDelayAsync(cancellationToken).ConfigureAwait(false);
        if (Faults.TimeoutNoAck)
        {
            WireLog.Record("FAULT", session.RemoteEndPoint, $"Timeout (no ACK) suppressed reply to {summary}", latencyMs: sw.Elapsed.TotalMilliseconds);
            return;
        }

        var forcedNak = Faults.ShouldInjectNak();
        if (forcedNak ||
            connect.Destination < 0 || connect.Destination >= _outputCount ||
            connect.Source < 0 || connect.Source >= _inputCount ||
            _protectedDestinations.Contains(connect.Destination))
        {
            var nakBytes = _codec.Encode(new Swp08NakMessage());
            if (forcedNak)
            {
                WireLog.Record("FAULT", session.RemoteEndPoint, $"Forced NAK on {summary}", ProtocolWireLog.FormatHexPreview(nakBytes.Span), sw.Elapsed.TotalMilliseconds);
            }
            await session.SendAsync(nakBytes, cancellationToken).ConfigureAwait(false);
            WireLog.Record("TX", session.RemoteEndPoint, "NAK", ProtocolWireLog.FormatHexPreview(nakBytes.Span), sw.Elapsed.TotalMilliseconds);
            return;
        }

        lock (_stateLock)
        {
            _routing[(connect.Matrix, connect.Level, connect.Destination)] = connect.Source;
        }

        var tallyBytes = _codec.Encode(
            new Swp08CrosspointTallyMessage(connect.Matrix, connect.Level, connect.Destination, connect.Source));

        await BroadcastAsync(tallyBytes, cancellationToken).ConfigureAwait(false);
        var ackBytes = _codec.Encode(new Swp08AckMessage());
        await session.SendAsync(ackBytes, cancellationToken).ConfigureAwait(false);
        WireLog.Record("TX", session.RemoteEndPoint, $"ACK + TALLY OUT {connect.Destination + 1}<-IN {connect.Source + 1}", ProtocolWireLog.FormatHexPreview(ackBytes.Span), sw.Elapsed.TotalMilliseconds);
    }

    private async Task BroadcastAsync(ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
    {
        foreach (var (id, session) in _clients)
        {
            try
            {
                await session.SendAsync(payload, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                if (_clients.TryRemove(id, out _))
                {
                    await session.DisposeAsync().ConfigureAwait(false);
                }
            }
        }
    }

    private sealed class ClientSession : IAsyncDisposable
    {
        private readonly TcpClient _client;
        private readonly FaultInjector _faults;
        private readonly SemaphoreSlim _sendLock = new(1, 1);

        public ClientSession(TcpClient client, FaultInjector faults)
        {
            _client = client;
            _faults = faults;
            Stream = client.GetStream();
            RemoteEndPoint = client.Client.RemoteEndPoint?.ToString() ?? "unknown";
        }

        public Guid Id { get; } = Guid.NewGuid();
        public NetworkStream Stream { get; }
        public string RemoteEndPoint { get; }

        public async Task SendAsync(ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
        {
            await _sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await _faults.WritePayloadAsync(Stream, payload, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _sendLock.Release();
            }
        }

        public ValueTask DisposeAsync()
        {
            _client.Dispose();
            _sendLock.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
