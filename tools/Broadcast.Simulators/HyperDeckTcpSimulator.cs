using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Broadcast.Core;
using Broadcast.Protocols.HyperDeck;
using Broadcast.Simulators.Profiles;

namespace Broadcast.Simulators;

public sealed class HyperDeckTcpSimulator : IAsyncDisposable
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly IPAddress _bindAddress;
    private readonly HyperDeckCodec _codec = new();
    private readonly string _modelName;
    private readonly string _protocolVersion;
    private readonly string _videoFormat;

    private readonly object _stateLock = new();
    private readonly Dictionary<int, StorageSlotInfo> _slots = new();
    private readonly List<MediaClipInfo> _clips = [];
    private readonly ConcurrentDictionary<Guid, ClientSession> _clients = new();

    private MediaTransportStatus _status = MediaTransportStatus.Stopped;
    private int _speed;
    private int? _activeSlotId = 1;
    private int? _activeClipId = 1;
    private long _timecodeFrames = 50L * 3600; // 01:00:00:00 at 50fps
    private string? _pendingRecordName;
    private long _recordStartFrames;

    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);
    private int _boundPort;
    private TcpListener? _listener;
    private CancellationTokenSource? _acceptCts;
    private Task? _acceptTask;
    private Timer? _tickTimer;
    private int _disposed;

    public HyperDeckTcpSimulator(
        HyperDeckProfileOptions? options = null,
        int port = HyperDeckConstants.DefaultPort,
        IPAddress? bindAddress = null,
        FaultInjectionOptions? faults = null)
    {
        options ??= new HyperDeckProfileOptions();
        if (port is < 0 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port), "Port must be between 0 and 65535.");
        }

        _boundPort = port;
        _bindAddress = bindAddress ?? IPAddress.Loopback;
        Faults = new FaultInjector(faults);
        _modelName = string.IsNullOrWhiteSpace(options.ModelName) ? "HyperDeck Studio HD Pro" : options.ModelName;
        _protocolVersion = string.IsNullOrWhiteSpace(options.ProtocolVersion) ? "1.12" : options.ProtocolVersion;
        _videoFormat = string.IsNullOrWhiteSpace(options.VideoFormat) ? "1080p50" : options.VideoFormat;

        _slots[1] = new StorageSlotInfo(1, options.Slot1Status, options.Slot1Volume, options.Slot1RemainingSeconds, _videoFormat);
        _slots[2] = new StorageSlotInfo(2, options.Slot2Status, options.Slot2Volume, options.Slot2RemainingSeconds, _videoFormat);

        if (options.InitialClips is { Count: > 0 })
        {
            foreach (var c in options.InitialClips)
            {
                _clips.Add(new MediaClipInfo(c.ClipId, c.Name, c.StartTimecode, c.Duration));
            }
        }
        else
        {
            _clips.Add(new MediaClipInfo(1, "ShowOpen_001.mov", "00:00:00:00", "00:02:15:00"));
            _clips.Add(new MediaClipInfo(2, "NewsBumper_002.mov", "00:02:15:00", "00:00:30:00"));
            _clips.Add(new MediaClipInfo(3, "ClosingCredits.mov", "00:02:45:00", "00:01:20:00"));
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
                protocol = "HyperDeck",
                modelName = _modelName,
                protocolVersion = _protocolVersion,
                videoFormat = _videoFormat,
                status = _status.ToString(),
                speed = _speed,
                activeSlotId = _activeSlotId,
                activeClipId = _activeClipId,
                timecode = FormatFrames(_timecodeFrames),
                slots = _slots.Values
                    .OrderBy(s => s.SlotId)
                    .Select(s => new
                    {
                        slotId = s.SlotId,
                        status = s.Status,
                        volumeName = s.VolumeName,
                        recordingTimeSeconds = s.RecordingTimeSeconds,
                        videoFormat = s.VideoFormat
                    })
                    .ToArray(),
                clips = _clips.Select(c => new
                {
                    clipId = c.ClipId,
                    name = c.Name,
                    startTimecode = c.StartTimecode,
                    duration = c.Duration
                }).ToArray(),
                clients = _clients.Values.Select(c => new { id = c.Id.ToString("N")[..8], remote = c.RemoteEndPoint }).ToArray(),
                faults = Faults.GetSnapshot()
            };
        }
    }

    public Task<string> ExecuteLocalActionAsync(string action, JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        var act = (action ?? string.Empty).Trim().ToLowerInvariant();
        HyperDeckMessage? notifyTransport = null;
        HyperDeckMessage? notifySlot = null;
        string result;

        lock (_stateLock)
        {
            switch (act)
            {
                case "play":
                    _status = MediaTransportStatus.Playing;
                    _speed = TryGetInt(parameters, "speed") ?? 100;
                    notifyTransport = BuildTransportMessageUnlocked(isAsync: true);
                    result = "Playing";
                    break;

                case "stop":
                    if (_status == MediaTransportStatus.Recording)
                    {
                        FinalizeRecordingUnlocked();
                    }
                    _status = MediaTransportStatus.Stopped;
                    _speed = 0;
                    notifyTransport = BuildTransportMessageUnlocked(isAsync: true);
                    result = "Stopped";
                    break;

                case "record":
                    if (!_activeSlotId.HasValue || !_slots.TryGetValue(_activeSlotId.Value, out var activeSlot) ||
                        !string.Equals(activeSlot.Status, "mounted", StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidOperationException("No mounted disk in active slot.");
                    }
                    _pendingRecordName = TryGetString(parameters, "name");
                    _recordStartFrames = _timecodeFrames;
                    _status = MediaTransportStatus.Recording;
                    _speed = 100;
                    notifyTransport = BuildTransportMessageUnlocked(isAsync: true);
                    result = "Recording";
                    break;

                case "toggle_slot_media":
                {
                    var slotId = TryGetInt(parameters, "slotId") ?? 1;
                    if (!_slots.TryGetValue(slotId, out var slot))
                    {
                        throw new ArgumentOutOfRangeException(nameof(parameters), $"Slot {slotId} does not exist.");
                    }
                    var nextStatus = string.Equals(slot.Status, "mounted", StringComparison.OrdinalIgnoreCase) ? "empty" : "mounted";
                    var updated = slot with { Status = nextStatus };
                    _slots[slotId] = updated;
                    notifySlot = BuildSlotMessageUnlocked(updated, isAsync: true);
                    result = $"Slot {slotId} -> {nextStatus}";
                    break;
                }

                case "set_disk_full":
                {
                    var slotId = TryGetInt(parameters, "slotId") ?? _activeSlotId ?? 1;
                    var remaining = Math.Max(0, TryGetInt(parameters, "remainingSeconds") ?? 0);
                    if (!_slots.TryGetValue(slotId, out var slot))
                    {
                        throw new ArgumentOutOfRangeException(nameof(parameters), $"Slot {slotId} does not exist.");
                    }
                    var updated = slot with { RecordingTimeSeconds = remaining };
                    _slots[slotId] = updated;
                    notifySlot = BuildSlotMessageUnlocked(updated, isAsync: true);
                    result = $"Slot {slotId} remaining -> {remaining}s";
                    break;
                }

                default:
                    throw new ArgumentException($"Unsupported HyperDeck action '{action}'.", nameof(action));
            }
        }

        WireLog.Record("SYS", "front-panel", result);
        if (notifyTransport is not null)
        {
            BroadcastAsync(notifyTransport, transportNotify: true, slotNotify: false);
        }
        if (notifySlot is not null)
        {
            BroadcastAsync(notifySlot, transportNotify: false, slotNotify: true);
        }

        return Task.FromResult(result);
    }

    private void FinalizeRecordingUnlocked()
    {
        var nextClipId = _clips.Count == 0 ? 1 : _clips.Max(c => c.ClipId) + 1;
        var clipName = string.IsNullOrWhiteSpace(_pendingRecordName)
            ? $"Clip_{nextClipId:000}.mov"
            : _pendingRecordName!;
        var durationFrames = Math.Max(50, _timecodeFrames - _recordStartFrames);
        _clips.Add(new MediaClipInfo(nextClipId, clipName, FormatFrames(_recordStartFrames), FormatFrames(durationFrames)));
        _activeClipId = nextClipId;
        _pendingRecordName = null;
    }

    private static int? TryGetInt(JsonElement? el, string name)
    {
        if (el is not { ValueKind: JsonValueKind.Object } obj) return null;
        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase) && prop.Value.TryGetInt32(out var val))
            {
                return val;
            }
        }
        return null;
    }

    private static string? TryGetString(JsonElement? el, string name)
    {
        if (el is not { ValueKind: JsonValueKind.Object } obj) return null;
        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase) && prop.Value.ValueKind == JsonValueKind.String)
            {
                return prop.Value.GetString();
            }
        }
        return null;
    }

    public string GetStatusSummary()
    {
        lock (_stateLock)
        {
            return $"Status={_status}, TC={FormatFrames(_timecodeFrames)}, Slot={_activeSlotId}, Clips={_clips.Count}, Clients={_clients.Count}";
        }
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
            var acceptCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _listener = listener;
            _acceptCts = acceptCts;
            _acceptTask = AcceptLoopAsync(listener, acceptCts.Token);
            _tickTimer = new Timer(_ => OnTick(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public async Task StopListeningAndDropClientsAsync()
    {
        TcpListener? listener;
        CancellationTokenSource? acceptCts;
        Task? acceptTask;
        Timer? tickTimer;

        await _lifecycleLock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            listener = _listener;
            acceptCts = _acceptCts;
            acceptTask = _acceptTask;
            tickTimer = _tickTimer;
            _listener = null;
            _acceptCts = null;
            _acceptTask = null;
            _tickTimer = null;
        }
        finally
        {
            _lifecycleLock.Release();
        }

        if (tickTimer is not null)
        {
            await tickTimer.DisposeAsync().ConfigureAwait(false);
        }

        if (acceptCts is not null)
        {
            await acceptCts.CancelAsync().ConfigureAwait(false);
        }

        try
        {
            listener?.Stop();
        }
        catch (SocketException)
        {
            // Ignore shutdown errors.
        }

        foreach (var (_, session) in _clients)
        {
            session.Close();
        }

        _clients.Clear();

        if (acceptTask is not null)
        {
            try
            {
                await acceptTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected.
            }
        }

        acceptCts?.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        await StopListeningAndDropClientsAsync().ConfigureAwait(false);
        _lifecycleLock.Dispose();
    }

    private void OnTick()
    {
        HyperDeckMessage? asyncTransport = null;
        HyperDeckMessage? asyncSlot = null;

        lock (_stateLock)
        {
            if (_status == MediaTransportStatus.Playing)
            {
                var delta = Math.Max(1, Math.Abs(_speed) / 2);
                _timecodeFrames += _speed < 0 ? -delta : delta;
                if (_timecodeFrames < 0)
                {
                    _timecodeFrames = 0;
                }

                asyncTransport = BuildTransportMessageUnlocked(isAsync: true);
            }
            else if (_status == MediaTransportStatus.Recording)
            {
                _timecodeFrames += 50;
                if (_activeSlotId.HasValue && _slots.TryGetValue(_activeSlotId.Value, out var slot) &&
                    slot.RecordingTimeSeconds > 0)
                {
                    var updated = slot with { RecordingTimeSeconds = Math.Max(0, slot.RecordingTimeSeconds - 1) };
                    _slots[slot.SlotId] = updated;
                    asyncSlot = BuildSlotMessageUnlocked(updated, isAsync: true);
                }

                asyncTransport = BuildTransportMessageUnlocked(isAsync: true);
            }
        }

        if (asyncTransport is not null)
        {
            BroadcastAsync(asyncTransport, transportNotify: true, slotNotify: false);
        }

        if (asyncSlot is not null)
        {
            BroadcastAsync(asyncSlot, transportNotify: false, slotNotify: true);
        }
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
            catch (Exception) when (cancellationToken.IsCancellationRequested || _listener is null)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            var session = new ClientSession(client);
            _clients[session.Id] = session;
            _ = HandleClientAsync(session, cancellationToken);
        }
    }

    private async Task HandleClientAsync(ClientSession session, CancellationToken cancellationToken)
    {
        try
        {
            var banner = new HyperDeckMessage(
                StatusCode: 500,
                StatusText: "connection info",
                Kind: HyperDeckMessageKind.ConnectionInfo,
                IsAsyncNotification: true,
                Fields: new Dictionary<string, string>
                {
                    ["protocol version"] = _protocolVersion,
                    ["model"] = _modelName
                },
                Clips: Array.Empty<MediaClipInfo>());

            await SendToClientAsync(session, _codec.Encode(banner), cancellationToken).ConfigureAwait(false);

            using var reader = new StreamReader(session.Stream, Utf8NoBom, detectEncodingFromByteOrderMarks: false, bufferSize: 1024, leaveOpen: true);
            while (!cancellationToken.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                if (line is null)
                {
                    break;
                }

                var trimmed = line.Trim();
                if (string.IsNullOrEmpty(trimmed))
                {
                    continue;
                }

                var sw = Stopwatch.StartNew();
                WireLog.Record("RX", session.RemoteEndPoint, trimmed, ProtocolWireLog.FormatAsciiPreview(trimmed));

                await Faults.ApplyResponseDelayAsync(cancellationToken).ConfigureAwait(false);
                if (Faults.TimeoutNoAck)
                {
                    WireLog.Record("FAULT", session.RemoteEndPoint, $"Timeout (no ACK) suppressed reply to '{trimmed}'", latencyMs: sw.Elapsed.TotalMilliseconds);
                    continue;
                }

                if (Faults.ShouldInjectNak())
                {
                    var err = ErrorMessage(100, "syntax error");
                    WireLog.Record("FAULT", session.RemoteEndPoint, $"Forced NAK/error on '{trimmed}'", latencyMs: sw.Elapsed.TotalMilliseconds);
                    await SendToClientAsync(session, _codec.Encode(err), cancellationToken).ConfigureAwait(false);
                    WireLog.Record("TX", session.RemoteEndPoint, "100 syntax error", "100 syntax error\\r\\n", sw.Elapsed.TotalMilliseconds);
                    continue;
                }

                var (response, notifyTransport, notifySlot) = ProcessCommand(session, trimmed);
                var encoded = _codec.Encode(response);
                await SendToClientAsync(session, encoded, cancellationToken).ConfigureAwait(false);
                WireLog.Record("TX", session.RemoteEndPoint, $"{response.StatusCode} {response.StatusText}", ProtocolWireLog.FormatAsciiPreview(encoded.Span), sw.Elapsed.TotalMilliseconds);

                if (notifyTransport is not null)
                {
                    BroadcastAsync(notifyTransport, transportNotify: true, slotNotify: false, excludeSessionId: null);
                }

                if (notifySlot is not null)
                {
                    BroadcastAsync(notifySlot, transportNotify: false, slotNotify: true, excludeSessionId: null);
                }
            }
        }
        catch (Exception)
        {
            // Client disconnected or simulator stopped.
        }
        finally
        {
            _clients.TryRemove(session.Id, out _);
            session.Close();
        }
    }

    private (HyperDeckMessage Response, HyperDeckMessage? AsyncTransport, HyperDeckMessage? AsyncSlot) ProcessCommand(
        ClientSession session,
        string line)
    {
        var lower = line.ToLowerInvariant();

        lock (_stateLock)
        {
            if (lower == "transport info")
            {
                return (BuildTransportMessageUnlocked(isAsync: false), null, null);
            }

            if (lower.StartsWith("slot info:", StringComparison.Ordinal))
            {
                var slotId = ParseIntAfter(line, "slot id:") ?? _activeSlotId ?? 1;
                if (!_slots.TryGetValue(slotId, out var slot))
                {
                    return (ErrorMessage(109, "out of range"), null, null);
                }

                return (BuildSlotMessageUnlocked(slot, isAsync: false), null, null);
            }

            if (lower == "clips get")
            {
                return (new HyperDeckMessage(
                    StatusCode: 205,
                    StatusText: "clips info",
                    Kind: HyperDeckMessageKind.ClipsInfo,
                    IsAsyncNotification: false,
                    Fields: new Dictionary<string, string>
                    {
                        ["clip count"] = _clips.Count.ToString(CultureInfo.InvariantCulture)
                    },
                    Clips: _clips.ToArray()), null, null);
            }

            if (lower.StartsWith("notify:", StringComparison.Ordinal))
            {
                var transportVal = ParseStringAfter(line, "transport:");
                if (transportVal is not null)
                {
                    session.NotifyTransport = string.Equals(transportVal, "true", StringComparison.OrdinalIgnoreCase);
                }

                var slotVal = ParseStringAfter(line, "slot:");
                if (slotVal is not null)
                {
                    session.NotifySlot = string.Equals(slotVal, "true", StringComparison.OrdinalIgnoreCase);
                }

                return (OkMessage(), null, null);
            }

            if (lower == "play" || lower.StartsWith("play:", StringComparison.Ordinal))
            {
                var speed = ParseIntAfter(line, "speed:") ?? 100;
                _status = MediaTransportStatus.Playing;
                _speed = speed;
                return (OkMessage(), BuildTransportMessageUnlocked(isAsync: true), null);
            }

            if (lower == "stop")
            {
                if (_status == MediaTransportStatus.Recording)
                {
                    var nextClipId = _clips.Count == 0 ? 1 : _clips.Max(c => c.ClipId) + 1;
                    var clipName = string.IsNullOrWhiteSpace(_pendingRecordName)
                        ? $"Clip_{nextClipId:000}.mov"
                        : _pendingRecordName!;
                    var durationFrames = Math.Max(50, _timecodeFrames - _recordStartFrames);
                    _clips.Add(new MediaClipInfo(nextClipId, clipName, FormatFrames(_recordStartFrames), FormatFrames(durationFrames)));
                    _activeClipId = nextClipId;
                    _pendingRecordName = null;
                }

                _status = MediaTransportStatus.Stopped;
                _speed = 0;
                return (OkMessage(), BuildTransportMessageUnlocked(isAsync: true), null);
            }

            if (lower == "record" || lower.StartsWith("record:", StringComparison.Ordinal))
            {
                if (!_activeSlotId.HasValue || !_slots.TryGetValue(_activeSlotId.Value, out var activeSlot) ||
                    !string.Equals(activeSlot.Status, "mounted", StringComparison.OrdinalIgnoreCase))
                {
                    return (ErrorMessage(105, "no disk"), null, null);
                }

                _pendingRecordName = ParseStringAfter(line, "name:");
                _recordStartFrames = _timecodeFrames;
                _status = MediaTransportStatus.Recording;
                _speed = 100;
                return (OkMessage(), BuildTransportMessageUnlocked(isAsync: true), null);
            }

            if (lower.StartsWith("slot select:", StringComparison.Ordinal))
            {
                var slotId = ParseIntAfter(line, "slot id:");
                if (!slotId.HasValue || !_slots.TryGetValue(slotId.Value, out var slot))
                {
                    return (ErrorMessage(109, "out of range"), null, null);
                }

                if (!string.Equals(slot.Status, "mounted", StringComparison.OrdinalIgnoreCase))
                {
                    return (ErrorMessage(105, "no disk"), null, null);
                }

                _activeSlotId = slotId.Value;
                return (OkMessage(), BuildTransportMessageUnlocked(isAsync: true), BuildSlotMessageUnlocked(slot, isAsync: true));
            }

            if (lower.StartsWith("goto:", StringComparison.Ordinal))
            {
                var clipId = ParseIntAfter(line, "clip id:");
                if (!clipId.HasValue || _clips.All(c => c.ClipId != clipId.Value))
                {
                    return (ErrorMessage(109, "out of range"), null, null);
                }

                _activeClipId = clipId.Value;
                return (OkMessage(), BuildTransportMessageUnlocked(isAsync: true), null);
            }

            return (ErrorMessage(100, "syntax error"), null, null);
        }
    }

    private HyperDeckMessage BuildTransportMessageUnlocked(bool isAsync) =>
        new(
            StatusCode: isAsync ? 508 : 208,
            StatusText: "transport info",
            Kind: isAsync ? HyperDeckMessageKind.AsyncTransportInfo : HyperDeckMessageKind.TransportInfo,
            IsAsyncNotification: isAsync,
            Fields: new Dictionary<string, string>
            {
                ["status"] = HyperDeckMessage.FormatTransportStatus(_status),
                ["speed"] = _speed.ToString(CultureInfo.InvariantCulture),
                ["slot id"] = _activeSlotId?.ToString(CultureInfo.InvariantCulture) ?? "none",
                ["clip id"] = _activeClipId?.ToString(CultureInfo.InvariantCulture) ?? "none",
                ["single clip"] = "false",
                ["display timecode"] = FormatFrames(_timecodeFrames),
                ["timecode"] = FormatFrames(_timecodeFrames),
                ["video format"] = _videoFormat,
                ["loop"] = "false"
            },
            Clips: Array.Empty<MediaClipInfo>());

    private static HyperDeckMessage BuildSlotMessageUnlocked(StorageSlotInfo slot, bool isAsync) =>
        new(
            StatusCode: isAsync ? 502 : 202,
            StatusText: "slot info",
            Kind: isAsync ? HyperDeckMessageKind.AsyncSlotInfo : HyperDeckMessageKind.SlotInfo,
            IsAsyncNotification: isAsync,
            Fields: new Dictionary<string, string>
            {
                ["slot id"] = slot.SlotId.ToString(CultureInfo.InvariantCulture),
                ["status"] = slot.Status,
                ["volume name"] = slot.VolumeName ?? "none",
                ["recording time"] = slot.RecordingTimeSeconds.ToString(CultureInfo.InvariantCulture),
                ["video format"] = slot.VideoFormat ?? "none"
            },
            Clips: Array.Empty<MediaClipInfo>());

    private static HyperDeckMessage OkMessage() =>
        new(200, "ok", HyperDeckMessageKind.Ok, false, new Dictionary<string, string>(), Array.Empty<MediaClipInfo>());

    private static HyperDeckMessage ErrorMessage(int code, string text) =>
        new(code, text, HyperDeckMessageKind.Error, false, new Dictionary<string, string>(), Array.Empty<MediaClipInfo>());

    private void BroadcastAsync(
        HyperDeckMessage message,
        bool transportNotify,
        bool slotNotify,
        Guid? excludeSessionId = null)
    {
        var payload = _codec.Encode(message);
        foreach (var (_, session) in _clients)
        {
            if (excludeSessionId.HasValue && session.Id == excludeSessionId.Value)
            {
                continue;
            }

            if ((transportNotify && session.NotifyTransport) || (slotNotify && session.NotifySlot))
            {
                _ = SendToClientSafeAsync(session, payload);
            }
        }
    }

    private static async Task SendToClientSafeAsync(ClientSession session, ReadOnlyMemory<byte> payload)
    {
        try
        {
            await SendToClientAsync(session, payload, CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
            // Ignore failed async send.
        }
    }

    private static async Task SendToClientAsync(ClientSession session, ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
    {
        await session.WriteLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await session.Stream.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
            await session.Stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            session.WriteLock.Release();
        }
    }

    private static int? ParseIntAfter(string line, string marker)
    {
        var raw = ParseStringAfter(line, marker);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var token = raw.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;
    }

    private static string? ParseStringAfter(string line, string marker)
    {
        var idx = line.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
        {
            return null;
        }

        var tail = line[(idx + marker.Length)..].Trim();
        return string.IsNullOrEmpty(tail) ? null : tail;
    }

    private static string FormatFrames(long totalFrames)
    {
        const long fps = 50;
        var frames = totalFrames % fps;
        var totalSeconds = totalFrames / fps;
        var seconds = totalSeconds % 60;
        var totalMinutes = totalSeconds / 60;
        var minutes = totalMinutes % 60;
        var hours = (totalMinutes / 60) % 24;
        return $"{hours:00}:{minutes:00}:{seconds:00}:{frames:00}";
    }

    private sealed class ClientSession(TcpClient client)
    {
        public Guid Id { get; } = Guid.NewGuid();
        public NetworkStream Stream { get; } = client.GetStream();
        public string RemoteEndPoint { get; } = client.Client.RemoteEndPoint?.ToString() ?? "unknown";
        public SemaphoreSlim WriteLock { get; } = new(1, 1);
        public bool NotifyTransport { get; set; }
        public bool NotifySlot { get; set; }

        public void Close()
        {
            try
            {
                client.Close();
                client.Dispose();
            }
            catch
            {
                // Ignore cleanup errors.
            }
        }
    }
}
