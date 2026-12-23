using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Broadcast.Protocols.EmberPlus;
using Broadcast.Simulators.Profiles;

namespace Broadcast.Simulators;

/// <summary>
/// TCP simulator implementing S101 framing/KeepAlive + Glow tree responses reusing Broadcast.Protocols.EmberPlus.
/// </summary>
public sealed class EmberPlusTcpSimulator : IAsyncDisposable
{
    private readonly IPAddress _bindAddress;
    private readonly string _rootIdentifier;
    private readonly string _rootDescription;
    private readonly S101Codec _s101Codec = new();

    private readonly object _stateLock = new();
    private readonly List<ParamEntry> _parameters = [];
    private readonly ConcurrentDictionary<Guid, ClientSession> _clients = new();
    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);

    private int _boundPort;
    private TcpListener? _listener;
    private CancellationTokenSource? _acceptCts;
    private Task? _acceptTask;
    private int _disposed;

    public EmberPlusTcpSimulator(
        EmberPlusProfileOptions? options = null,
        int port = S101Constants.DefaultPort,
        IPAddress? bindAddress = null,
        FaultInjectionOptions? faults = null)
    {
        options ??= new EmberPlusProfileOptions();
        if (port is < 0 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port), "Port must be between 0 and 65535.");
        }

        _boundPort = port;
        _bindAddress = bindAddress ?? IPAddress.Loopback;
        _rootIdentifier = string.IsNullOrWhiteSpace(options.RootIdentifier) ? "Root" : options.RootIdentifier.Trim();
        _rootDescription = string.IsNullOrWhiteSpace(options.RootDescription) ? "Simulated Ember+ Device" : options.RootDescription.Trim();
        Faults = new FaultInjector(faults);

        if (options.Parameters is { Count: > 0 })
        {
            foreach (var seed in options.Parameters)
            {
                _parameters.Add(new ParamEntry(seed.Path, seed.Identifier, seed.Description, seed.Value, seed.Unit));
            }
        }
        else
        {
            _parameters.Add(new ParamEntry([1, 1], "device_name", "Device Name", _rootDescription, null));
            _parameters.Add(new ParamEntry([1, 2], "cpu_temp", "CPU Temperature", 52.0, "C"));
            _parameters.Add(new ParamEntry([1, 3], "psu_ok", "PSU Status", true, null));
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
                protocol = "EmberPlus",
                rootIdentifier = _rootIdentifier,
                rootDescription = _rootDescription,
                parameters = _parameters
                    .Select(p => new
                    {
                        path = string.Join(".", p.Path),
                        identifier = p.Identifier,
                        description = p.Description,
                        value = p.Value,
                        unit = p.Unit
                    })
                    .ToArray(),
                clients = _clients.Values.Select(c => new { id = c.Id.ToString("N")[..8], remote = c.RemoteEndPoint }).ToArray(),
                faults = Faults.GetSnapshot()
            };
        }
    }

    public async Task SetParameterAsync(string pathOrIdentifier, object? value, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pathOrIdentifier);
        var key = pathOrIdentifier.Trim();

        GlowParameterInfo updatedInfo;
        lock (_stateLock)
        {
            var entry = _parameters.FirstOrDefault(p =>
                string.Equals(string.Join(".", p.Path), key, StringComparison.Ordinal) ||
                string.Equals(p.Identifier, key, StringComparison.OrdinalIgnoreCase));

            if (entry is null)
            {
                throw new ArgumentException($"Parameter '{pathOrIdentifier}' not found.", nameof(pathOrIdentifier));
            }

            entry.Value = value;
            updatedInfo = new GlowParameterInfo(entry.Path, entry.Identifier, entry.Description, entry.Value);
        }

        WireLog.Record("SYS", "front-panel", $"Set Ember+ {string.Join(".", updatedInfo.Path)} = {value}");
        var glow = GlowCodec.EncodeTreePacket(new GlowTreePacket([], [updatedInfo]));
        var frame = _s101Codec.Encode(S101Frame.CreateEmberData(glow));
        await BroadcastAsync(frame, cancellationToken).ConfigureAwait(false);
    }

    public async Task StartListeningAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);

        await _lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_listener is not null)
            {
                return;
            }

            var listener = new TcpListener(_bindAddress, _boundPort);
            listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            listener.Start();
            Volatile.Write(ref _boundPort, ((IPEndPoint)listener.LocalEndpoint).Port);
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
        var cts = _acceptCts;
        var task = _acceptTask;
        var listener = _listener;

        _acceptCts = null;
        _acceptTask = null;
        _listener = null;

        if (cts is not null)
        {
            await cts.CancelAsync().ConfigureAwait(false);
        }

        listener?.Stop();

        foreach (var (id, session) in _clients.ToArray())
        {
            if (_clients.TryRemove(id, out _))
            {
                await session.DisposeAsync().ConfigureAwait(false);
            }
        }

        if (task is not null)
        {
            try
            {
                await task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected.
            }
        }

        cts?.Dispose();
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
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException)
            {
                break;
            }

            client.NoDelay = true;
            var session = new ClientSession(client, Faults);
            _clients[session.Id] = session;
            WireLog.Record("SYS", session.RemoteEndPoint, "Ember+ client connected");
            _ = HandleClientAsync(session, cancellationToken);
        }
    }

    private async Task HandleClientAsync(ClientSession session, CancellationToken cancellationToken)
    {
        var buffer = new byte[4096];
        var accumulated = new List<byte>();

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var read = await session.Stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                for (var i = 0; i < read; i++)
                {
                    accumulated.Add(buffer[i]);
                }

                var mem = new ReadOnlyMemory<byte>(accumulated.ToArray());
                while (_s101Codec.TryDecode(ref mem, out var frame))
                {
                    if (frame is not null)
                    {
                        await HandleFrameAsync(session, frame, cancellationToken).ConfigureAwait(false);
                    }
                }

                var remaining = mem.ToArray();
                accumulated.Clear();
                accumulated.AddRange(remaining);
            }
        }
        catch (Exception)
        {
            // Client disconnected or simulator stopped.
        }
        finally
        {
            if (_clients.TryRemove(session.Id, out var removed))
            {
                await removed.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private async Task HandleFrameAsync(ClientSession session, S101Frame frame, CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();

        if (frame.Command == S101Command.KeepAliveRequest)
        {
            WireLog.Record("RX", session.RemoteEndPoint, "S101 KeepAliveRequest");
            if (Faults.TimeoutNoAck)
            {
                WireLog.Record("FAULT", session.RemoteEndPoint, "Timeout suppressed KeepAliveResponse");
                return;
            }

            var ka = _s101Codec.Encode(S101Frame.CreateKeepAliveResponse());
            await session.SendAsync(ka, cancellationToken).ConfigureAwait(false);
            WireLog.Record("TX", session.RemoteEndPoint, "S101 KeepAliveResponse", ProtocolWireLog.FormatHexPreview(ka.Span), sw.Elapsed.TotalMilliseconds);
            return;
        }

        if (frame.Command == S101Command.EmberPacket)
        {
            WireLog.Record("RX", session.RemoteEndPoint, $"S101 EmberPacket ({frame.Payload.Length}B)", ProtocolWireLog.FormatHexPreview(frame.Payload.Span));
            await Faults.ApplyResponseDelayAsync(cancellationToken).ConfigureAwait(false);
            if (Faults.TimeoutNoAck)
            {
                WireLog.Record("FAULT", session.RemoteEndPoint, "Timeout suppressed Glow directory response", latencyMs: sw.Elapsed.TotalMilliseconds);
                return;
            }

            GlowTreePacket packet;
            lock (_stateLock)
            {
                var nodes = new[]
                {
                    new GlowNodeInfo([1], _rootIdentifier, _rootDescription, IsOnline: true)
                };
                var parms = _parameters
                    .Select(p => new GlowParameterInfo(p.Path, p.Identifier, p.Description, p.Value))
                    .ToArray();
                packet = new GlowTreePacket(nodes, parms);
            }

            var glowBytes = GlowCodec.EncodeTreePacket(packet);
            var responseFrame = _s101Codec.Encode(S101Frame.CreateEmberData(glowBytes));
            await session.SendAsync(responseFrame, cancellationToken).ConfigureAwait(false);
            WireLog.Record("TX", session.RemoteEndPoint, $"Glow tree ({packet.Parameters.Count} params)", ProtocolWireLog.FormatHexPreview(responseFrame.Span), sw.Elapsed.TotalMilliseconds);
        }
    }

    private async Task BroadcastAsync(ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
    {
        foreach (var (id, session) in _clients.ToArray())
        {
            try
            {
                await session.SendAsync(payload, cancellationToken).ConfigureAwait(false);
                WireLog.Record("TX", session.RemoteEndPoint, $"Push Glow update ({payload.Length}B)", ProtocolWireLog.FormatHexPreview(payload.Span));
            }
            catch
            {
                if (_clients.TryRemove(id, out var removed))
                {
                    await removed.DisposeAsync().ConfigureAwait(false);
                }
            }
        }
    }

    private sealed class ParamEntry(int[] path, string identifier, string? description, object? value, string? unit)
    {
        public int[] Path { get; } = path;
        public string Identifier { get; } = identifier;
        public string? Description { get; } = description;
        public object? Value { get; set; } = value;
        public string? Unit { get; } = unit;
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
