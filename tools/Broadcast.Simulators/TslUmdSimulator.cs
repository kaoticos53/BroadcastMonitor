using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Broadcast.Core;
using Broadcast.Protocols.TslUmd;
using Broadcast.Simulators.Profiles;

namespace Broadcast.Simulators;

public sealed class TslUmdSimulator : IAsyncDisposable
{
    private readonly IPAddress _bindAddress;
    private readonly bool _useTcp;
    private readonly TslUmdVersion _version;
    private readonly bool _useDleStx;
    private readonly byte _brightness;
    private readonly int _autoCycleMs;
    private readonly TslUmdCodec _codec;

    private readonly object _stateLock = new();
    private readonly Dictionary<(int Screen, int Index), UmdUpdate> _displays = new();
    private readonly ConcurrentDictionary<Guid, TcpSession> _tcpClients = new();
    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);

    private int _boundPort;
    private TcpListener? _tcpListener;
    private UdpClient? _udpClient;
    private IPEndPoint? _lastUdpSender;
    private CancellationTokenSource? _loopCts;
    private Task? _loopTask;
    private Task? _autoCycleTask;
    private int _disposed;

    public TslUmdSimulator(
        int port = TslUmdConstants.DefaultPort,
        bool useTcp = false,
        TslUmdVersion version = TslUmdVersion.V50,
        bool useDleStx = false,
        IPAddress? bindAddress = null)
        : this(
            new TslUmdProfileOptions
            {
                Version = version == TslUmdVersion.V31 ? "3.1" : "5.0",
                Transport = useTcp ? "tcp" : "udp",
                DleStx = useDleStx
            },
            port,
            bindAddress)
    {
    }

    public TslUmdSimulator(
        TslUmdProfileOptions options,
        int port = TslUmdConstants.DefaultPort,
        IPAddress? bindAddress = null,
        FaultInjectionOptions? faults = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (port is < 0 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port), "Port must be between 0 and 65535.");
        }

        _boundPort = port;
        Faults = new FaultInjector(faults);
        _useTcp = options.UseTcp;
        _version = options.ParsedVersion;
        _useDleStx = _version == TslUmdVersion.V50 && options.DleStx;
        _brightness = Math.Clamp(options.Brightness, (byte)0, (byte)TslUmdConstants.MaxBrightness);
        _autoCycleMs = Math.Max(0, options.AutoCycleMs);
        _codec = new TslUmdCodec(_version);
        _bindAddress = bindAddress ?? IPAddress.Loopback;

        if (options.InitialDisplays is not null)
        {
            foreach (var entry in options.InitialDisplays)
            {
                var update = new UmdUpdate(
                    entry.Index,
                    entry.Text ?? string.Empty,
                    entry.LeftTally,
                    entry.RightTally,
                    entry.TextTally,
                    entry.Screen);
                _displays[(update.Screen, update.Index)] = update;
            }
        }
    }

    public FaultInjector Faults { get; }

    public ProtocolWireLog WireLog { get; } = new();

    public IPAddress BindAddress => _bindAddress;

    public int Port => Volatile.Read(ref _boundPort);

    public bool IsListening => _useTcp ? _tcpListener is not null : _udpClient is not null;

    public int ConnectedClientCount => _tcpClients.Count;

    public object GetStateSnapshot()
    {
        lock (_stateLock)
        {
            return new
            {
                protocol = "TslUmd",
                version = _version == TslUmdVersion.V31 ? "3.1" : "5.0",
                transport = _useTcp ? "tcp" : "udp",
                dleStx = _useDleStx,
                brightness = _brightness,
                displays = _displays.Values
                    .OrderBy(d => d.Screen)
                    .ThenBy(d => d.Index)
                    .Select(d => new
                    {
                        screen = d.Screen,
                        index = d.Index,
                        text = d.Text,
                        leftTally = d.LeftTally.ToString(),
                        rightTally = d.RightTally.ToString(),
                        textTally = d.TextTally.ToString()
                    })
                    .ToArray(),
                clients = _tcpClients.Values.Select(c => new { id = c.Id.ToString("N")[..8], remote = c.RemoteEndPoint }).ToArray(),
                faults = Faults.GetSnapshot()
            };
        }
    }

    public IReadOnlyList<UmdUpdate> GetDisplaysSnapshot()
    {
        lock (_stateLock)
        {
            return _displays.Values
                .OrderBy(d => d.Screen)
                .ThenBy(d => d.Index)
                .ToArray();
        }
    }

    public async Task StartListeningAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);

        await _lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
            if (IsListening)
            {
                return;
            }

            _loopCts = new CancellationTokenSource();
            if (_useTcp)
            {
                var listener = new TcpListener(_bindAddress, _boundPort);
                listener.Start();
                _boundPort = ((IPEndPoint)listener.LocalEndpoint).Port;
                _tcpListener = listener;
                _loopTask = AcceptTcpLoopAsync(listener, _loopCts.Token);
            }
            else
            {
                var udp = new UdpClient(new IPEndPoint(_bindAddress, _boundPort));
                _boundPort = ((IPEndPoint)udp.Client.LocalEndPoint!).Port;
                _udpClient = udp;
                _loopTask = Task.Run(() => UdpReceiveLoopAsync(udp, _loopCts.Token), CancellationToken.None);
            }

            if (_autoCycleMs > 0)
            {
                _autoCycleTask = RunAutoCycleLoopAsync(_loopCts.Token);
            }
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

    public async Task SendUpdateAsync(
        UmdUpdate update,
        IPEndPoint? targetEndPoint = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);

        RecordUpdate(update);
        await Faults.ApplyResponseDelayAsync(cancellationToken).ConfigureAwait(false);

        var encoded = _codec.Encode(new TslUmdMessage(
            Version: _version,
            Update: update,
            Brightness: _brightness,
            UseDleStx: _useDleStx));

        WireLog.Record("TX", targetEndPoint?.ToString() ?? (_useTcp ? "tcp-clients" : "last-sender"), $"UMD S{update.Screen}:#{update.Index} '{update.Text}' ({update.LeftTally}/{update.RightTally})", ProtocolWireLog.FormatHexPreview(encoded.Span));

        if (_useTcp)
        {
            foreach (var (id, session) in _tcpClients)
            {
                try
                {
                    await session.SendAsync(encoded, cancellationToken).ConfigureAwait(false);
                }
                catch
                {
                    if (_tcpClients.TryRemove(id, out _))
                    {
                        await session.DisposeAsync().ConfigureAwait(false);
                    }
                }
            }

            return;
        }

        var udp = _udpClient ?? throw new InvalidOperationException("UDP simulator is not listening.");
        IPEndPoint? destination;
        lock (_stateLock)
        {
            destination = targetEndPoint ?? _lastUdpSender;
        }

        if (destination is not null)
        {
            await udp.SendAsync(encoded, destination, cancellationToken).ConfigureAwait(false);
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
        var cts = _loopCts;
        var loopTask = _loopTask;
        var autoCycleTask = _autoCycleTask;
        var listener = _tcpListener;
        var udp = _udpClient;

        _loopCts = null;
        _loopTask = null;
        _autoCycleTask = null;
        _tcpListener = null;
        _udpClient = null;

        if (cts is not null)
        {
            await cts.CancelAsync().ConfigureAwait(false);
        }

        listener?.Stop();
        udp?.Dispose();

        foreach (var (id, session) in _tcpClients)
        {
            if (_tcpClients.TryRemove(id, out _))
            {
                await session.DisposeAsync().ConfigureAwait(false);
            }
        }

        foreach (var task in new[] { loopTask, autoCycleTask })
        {
            if (task is null) continue;
            try
            {
                await task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected on stop.
            }
        }

        cts?.Dispose();
    }

    private async Task UdpReceiveLoopAsync(UdpClient udp, CancellationToken cancellationToken)
    {
        var codec = new TslUmdCodec(_version);

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var result = await udp.ReceiveAsync(cancellationToken).ConfigureAwait(false);
                var remote = result.RemoteEndPoint.ToString();
                if (Faults.ShouldDropPacket())
                {
                    WireLog.Record("FAULT", remote, $"Packet loss dropped UDP datagram ({result.Buffer.Length}B)", ProtocolWireLog.FormatHexPreview(result.Buffer));
                    continue;
                }

                lock (_stateLock)
                {
                    _lastUdpSender = result.RemoteEndPoint;
                }

                ReadOnlyMemory<byte> slice = result.Buffer;
                var decodedCount = 0;
                while (!slice.IsEmpty && codec.TryDecode(ref slice, out var msg))
                {
                    if (msg is not null)
                    {
                        decodedCount++;
                        RecordUpdate(msg.Update);
                        WireLog.Record("RX", remote, $"UMD S{msg.Update.Screen}:#{msg.Update.Index} '{msg.Update.Text}' ({msg.Update.LeftTally}/{msg.Update.RightTally})", ProtocolWireLog.FormatHexPreview(result.Buffer));
                    }
                }

                if (result.Buffer.Length > 0 && decodedCount == 0)
                {
                    WireLog.Record("FAULT", remote, $"UDP datagram decoded 0 TSL UMD messages ({result.Buffer.Length}B)", ProtocolWireLog.FormatHexPreview(result.Buffer));
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (SocketException ex)
            {
                WireLog.Record("FAULT", "udp", $"UDP socket error: {ex.SocketErrorCode} ({ex.Message})");
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (InvalidDataException ex)
            {
                WireLog.Record("FAULT", "udp", $"Malformed TSL UMD datagram: {ex.Message}");
            }
        }
    }

    private async Task AcceptTcpLoopAsync(TcpListener listener, CancellationToken cancellationToken)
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

            var session = new TcpSession(client, Faults);
            _tcpClients[session.Id] = session;
            _ = HandleTcpClientAsync(session, cancellationToken);
        }
    }

    private async Task HandleTcpClientAsync(TcpSession session, CancellationToken cancellationToken)
    {
        var codec = new TslUmdCodec(_version);
        var buffer = new byte[4096];

        try
        {
            UmdUpdate[] initialSnapshot;
            lock (_stateLock)
            {
                initialSnapshot = _displays.Values.OrderBy(d => d.Screen).ThenBy(d => d.Index).ToArray();
            }

            foreach (var update in initialSnapshot)
            {
                var bytes = _codec.Encode(new TslUmdMessage(_version, update, _brightness, _useDleStx));
                await session.SendAsync(bytes, cancellationToken).ConfigureAwait(false);
            }

            while (!cancellationToken.IsCancellationRequested)
            {
                var read = await session.Stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                var messages = codec.Feed(buffer.AsSpan(0, read));
                foreach (var msg in messages)
                {
                    RecordUpdate(msg.Update);
                    WireLog.Record("RX", session.RemoteEndPoint, $"UMD S{msg.Update.Screen}:#{msg.Update.Index} '{msg.Update.Text}' ({msg.Update.LeftTally}/{msg.Update.RightTally})", ProtocolWireLog.FormatHexPreview(buffer.AsSpan(0, read)));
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
            // Disposed.
        }
        finally
        {
            if (_tcpClients.TryRemove(session.Id, out _))
            {
                await session.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private async Task RunAutoCycleLoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(_autoCycleMs));
        var step = 0;

        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                var snapshot = GetDisplaysSnapshot();
                if (snapshot.Count == 0)
                {
                    var idx = step++ % 8;
                    await SendUpdateAsync(
                        new UmdUpdate(idx, $"CAM {idx + 1}", TallyState.Red, TallyState.Off, TallyState.Off),
                        cancellationToken: cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    var activeIndex = step++ % snapshot.Count;
                    for (var i = 0; i < snapshot.Count; i++)
                    {
                        var current = snapshot[i];
                        var nextTally = i == activeIndex ? TallyState.Red : TallyState.Green;
                        await SendUpdateAsync(
                            current with { LeftTally = nextTally },
                            cancellationToken: cancellationToken).ConfigureAwait(false);
                    }
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
    }

    private void RecordUpdate(UmdUpdate update)
    {
        lock (_stateLock)
        {
            _displays[(update.Screen, update.Index)] = update;
        }
    }

    private sealed class TcpSession : IAsyncDisposable
    {
        private readonly TcpClient _client;
        private readonly FaultInjector _faults;
        private readonly SemaphoreSlim _sendLock = new(1, 1);

        public TcpSession(TcpClient client, FaultInjector faults)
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
