using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Broadcast.Protocols.Nmos;
using Broadcast.Simulators.Profiles;

namespace Broadcast.Simulators;

public sealed class NmosHttpSimulator : IAsyncDisposable
{
    public const int DefaultPort = 8010;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IPAddress _bindAddress;
    private readonly int _requestedPort;
    private readonly string _nodeId = "10000000-0000-4000-8000-000000000001";
    private readonly string _deviceId = "20000000-0000-4000-8000-000000000001";
    private readonly string _nodeLabel;
    private readonly string _deviceLabel;
    private readonly string _queryApiVersion;
    private readonly string _connectionApiVersion;

    private readonly object _stateLock = new();
    private readonly List<NmosSenderEntry> _senders = [];
    private readonly List<NmosReceiverEntry> _receivers = [];
    private readonly Dictionary<int, int> _routesByReceiverIndex = [];
    private readonly Dictionary<string, NmosReceiverConnectionState> _connectionStatesByReceiverId = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<Guid, TcpClient> _clients = new();

    private TcpListener? _listener;
    private CancellationTokenSource? _acceptCts;
    private Task? _acceptLoopTask;
    private int _resolvedPort;
    private int _nextSenderNumber = 1;
    private int _disposed;

    public NmosHttpSimulator(
        int port = DefaultPort,
        int senderCount = 8,
        int receiverCount = 8,
        IPAddress? bindAddress = null,
        FaultInjectionOptions? faultOptions = null)
        : this(
            new NmosProfileOptions
            {
                SenderCount = senderCount,
                ReceiverCount = receiverCount
            },
            port,
            bindAddress,
            faultOptions)
    {
    }

    public NmosHttpSimulator(
        NmosProfileOptions options,
        int port = DefaultPort,
        IPAddress? bindAddress = null,
        FaultInjectionOptions? faultOptions = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.SenderCount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "SenderCount must be greater than zero.");
        }

        if (options.ReceiverCount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "ReceiverCount must be greater than zero.");
        }

        _requestedPort = port;
        _resolvedPort = port;
        _bindAddress = bindAddress ?? IPAddress.Loopback;
        _nodeLabel = string.IsNullOrWhiteSpace(options.NodeLabel) ? "Simulated NMOS Node" : options.NodeLabel.Trim();
        _deviceLabel = string.IsNullOrWhiteSpace(options.DeviceLabel) ? "Simulated ST 2110 Device" : options.DeviceLabel.Trim();
        _queryApiVersion = NormalizeVersion(options.QueryApiVersion, NmosConstants.DefaultQueryApiVersion);
        _connectionApiVersion = NormalizeVersion(options.ConnectionApiVersion, NmosConstants.DefaultConnectionApiVersion);
        Faults = new FaultInjector(faultOptions);

        for (var i = 0; i < options.SenderCount; i++)
        {
            var id = BuildSenderId(i + 1);
            var label = options.SenderLabels is not null && options.SenderLabels.TryGetValue(i, out var custom) && !string.IsNullOrWhiteSpace(custom)
                ? custom
                : $"ST2110 TX {i + 1}";
            var format = NmosConstants.FormatVideo;
            _senders.Add(new NmosSenderEntry(i, id, label, format, $"239.100.1.{i + 1}", 20000 + i));
        }

        _nextSenderNumber = options.SenderCount + 1;

        for (var i = 0; i < options.ReceiverCount; i++)
        {
            var id = BuildReceiverId(i + 1);
            var label = options.ReceiverLabels is not null && options.ReceiverLabels.TryGetValue(i, out var custom) && !string.IsNullOrWhiteSpace(custom)
                ? custom
                : $"ST2110 RX {i + 1}";
            var format = options.ReceiverFormats is not null && options.ReceiverFormats.TryGetValue(i, out var fmt) && !string.IsNullOrWhiteSpace(fmt)
                ? fmt
                : NmosConstants.FormatVideo;

            _receivers.Add(new NmosReceiverEntry(i, id, label, format));

            int? initialSource = null;
            if (options.InitialRoutes is not null &&
                options.InitialRoutes.TryGetValue(i, out var mappedSrc) &&
                mappedSrc >= 0 && mappedSrc < _senders.Count)
            {
                initialSource = mappedSrc;
            }
            else if (i < _senders.Count)
            {
                initialSource = i;
            }

            if (initialSource.HasValue)
            {
                var sender = _senders[initialSource.Value];
                _routesByReceiverIndex[i] = initialSource.Value;
                _connectionStatesByReceiverId[id] = new NmosReceiverConnectionState(
                    Id: id,
                    SenderId: sender.Id,
                    MasterEnable: true,
                    Activation: new NmosActivationResponse(
                        NmosConstants.ActivationModeImmediate,
                        RequestedTime: null,
                        ActivationTime: BuildTaiTimestamp()),
                    TransportFile: new NmosTransportFile(BuildSdp(sender), NmosConstants.SdpMediaType),
                    TransportParams: []);
            }
            else
            {
                _connectionStatesByReceiverId[id] = new NmosReceiverConnectionState(
                    Id: id,
                    SenderId: null,
                    MasterEnable: false,
                    Activation: new NmosActivationResponse(null, null, null),
                    TransportFile: new NmosTransportFile(null, null),
                    TransportParams: []);
            }
        }
    }

    public IPAddress BindAddress => _bindAddress;
    public int Port => _resolvedPort;
    public bool IsListening => _listener is not null;
    public int ConnectedClientCount => _clients.Count;
    public FaultInjector Faults { get; }
    public ProtocolWireLog WireLog { get; } = new();
    public string QueryApiVersion => _queryApiVersion;
    public string ConnectionApiVersion => _connectionApiVersion;

    public object GetStateSnapshot()
    {
        lock (_stateLock)
        {
            return new
            {
                protocol = "Nmos",
                nodeLabel = _nodeLabel,
                deviceLabel = _deviceLabel,
                queryApiVersion = _queryApiVersion,
                connectionApiVersion = _connectionApiVersion,
                senders = _senders.Select(s => new { id = s.Id, index = s.Index, label = s.Label, format = s.Format, multicastIp = s.MulticastIp, port = s.Port }).ToArray(),
                receivers = _receivers.Select(r => new
                {
                    id = r.Id,
                    index = r.Index,
                    label = r.Label,
                    format = r.Format,
                    routedSenderIndex = _routesByReceiverIndex.TryGetValue(r.Index, out var src) ? (int?)src : null
                }).ToArray(),
                routing = _routesByReceiverIndex.ToDictionary(kvp => kvp.Key.ToString(), kvp => kvp.Value),
                faults = Faults.GetSnapshot()
            };
        }
    }

    public bool RemoveDynamicSender(string senderId)
    {
        if (string.IsNullOrWhiteSpace(senderId)) return false;
        lock (_stateLock)
        {
            var idx = _senders.FindIndex(s => string.Equals(s.Id, senderId.Trim(), StringComparison.Ordinal));
            if (idx < 0) return false;
            var removed = _senders[idx];
            _senders.RemoveAt(idx);
            var toUnroute = _routesByReceiverIndex.Where(kvp => kvp.Value == removed.Index).Select(kvp => kvp.Key).ToArray();
            foreach (var rx in toUnroute)
            {
                _routesByReceiverIndex.Remove(rx);
            }
            WireLog.Record("SYS", "front-panel", $"Removed sender '{removed.Label}' ({removed.Id})");
            return true;
        }
    }

    public IReadOnlyDictionary<int, int> GetRoutingSnapshot()
    {
        lock (_stateLock)
        {
            return new Dictionary<int, int>(_routesByReceiverIndex);
        }
    }

    public NmosSender AddDynamicSender(string label, string? format = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);

        lock (_stateLock)
        {
            var number = _nextSenderNumber++;
            var index = _senders.Count;
            var id = BuildSenderId(number);
            var effectiveFormat = string.IsNullOrWhiteSpace(format) ? NmosConstants.FormatVideo : format.Trim();
            var entry = new NmosSenderEntry(index, id, label.Trim(), effectiveFormat, $"239.100.1.{Math.Min(number, 250)}", 20000 + number);
            _senders.Add(entry);
            WireLog.Record("SYS", "front-panel", $"Added dynamic sender '{entry.Label}' ({entry.Id})");

            return new NmosSender(
                Id: entry.Id,
                Version: BuildTaiTimestamp(),
                Label: entry.Label,
                Description: $"Dynamic {entry.Format}",
                FlowId: entry.Id,
                Transport: "urn:x-nmos:transport:rtp.mcast",
                DeviceId: _deviceId,
                ManifestHref: $"http://{_bindAddress}:{_resolvedPort}/x-nmos/connection/{_connectionApiVersion}/single/senders/{entry.Id}/transportfile",
                InterfaceBindings: ["eth0"],
                Subscription: new NmosSenderSubscription(null, true),
                Format: entry.Format);
        }
    }

    public Task StartListeningAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        cancellationToken.ThrowIfCancellationRequested();

        if (_listener is not null)
        {
            return Task.CompletedTask;
        }

        var portToBind = _resolvedPort > 0 ? _resolvedPort : _requestedPort;
        var listener = new TcpListener(_bindAddress, portToBind);
        listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        listener.Start();

        _resolvedPort = ((IPEndPoint)listener.LocalEndpoint).Port;
        _listener = listener;
        _acceptCts = new CancellationTokenSource();
        _acceptLoopTask = Task.Run(() => AcceptLoopAsync(listener, _acceptCts.Token));

        return Task.CompletedTask;
    }

    public async Task StopListeningAndDropClientsAsync(CancellationToken cancellationToken = default)
    {
        var acceptCts = Interlocked.Exchange(ref _acceptCts, null);
        var listener = Interlocked.Exchange(ref _listener, null);
        var acceptTask = Interlocked.Exchange(ref _acceptLoopTask, null);

        if (acceptCts is not null)
        {
            await acceptCts.CancelAsync().ConfigureAwait(false);
        }

        listener?.Stop();
        listener?.Dispose();

        foreach (var (_, client) in _clients.ToArray())
        {
            try
            {
                client.Close();
                client.Dispose();
            }
            catch
            {
                // Ignore socket errors during forced drop.
            }
        }
        _clients.Clear();

        if (acceptTask is not null)
        {
            try
            {
                await acceptTask.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                // Expected during shutdown.
            }
        }

        acceptCts?.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await StopListeningAndDropClientsAsync(CancellationToken.None).ConfigureAwait(false);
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
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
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

            var clientId = Guid.NewGuid();
            _clients[clientId] = client;
            _ = Task.Run(() => HandleClientAsync(clientId, client, cancellationToken), CancellationToken.None);
        }
    }

    private async Task HandleClientAsync(Guid clientId, TcpClient client, CancellationToken cancellationToken)
    {
        var remote = client.Client.RemoteEndPoint?.ToString() ?? "unknown";
        try
        {
            using (client)
            await using (var stream = client.GetStream())
            {
                var request = await ReadHttpRequestAsync(stream, cancellationToken).ConfigureAwait(false);
                if (request is null)
                {
                    return;
                }

                var sw = Stopwatch.StartNew();
                WireLog.Record("RX", remote, $"{request.Method} {request.Path}", ProtocolWireLog.FormatAsciiPreview(request.Body));

                await Faults.ApplyResponseDelayAsync(cancellationToken).ConfigureAwait(false);
                if (Faults.TimeoutNoAck)
                {
                    WireLog.Record("FAULT", remote, $"Timeout (no ACK) suppressed reply to {request.Method} {request.Path}", latencyMs: sw.Elapsed.TotalMilliseconds);
                    return;
                }

                var response = HandleRequest(request);
                if (Faults.ForceNak && request.Method.Equals("PATCH", StringComparison.OrdinalIgnoreCase))
                {
                    WireLog.Record("FAULT", remote, $"Forced error on {request.Method} {request.Path}", latencyMs: sw.Elapsed.TotalMilliseconds);
                }

                var payload = FormatHttpResponse(response);
                await Faults.WritePayloadAsync(stream, payload, cancellationToken).ConfigureAwait(false);
                WireLog.Record("TX", remote, $"{response.StatusCode} {response.ReasonPhrase}", ProtocolWireLog.FormatAsciiPreview(response.Body), sw.Elapsed.TotalMilliseconds);
            }
        }
        catch
        {
            // Ignore malformed or dropped client connections.
        }
        finally
        {
            _clients.TryRemove(clientId, out _);
        }
    }

    private HttpResponse HandleRequest(HttpRequest request)
    {
        var method = request.Method.ToUpperInvariant();
        var path = request.Path;
        var hostHeader = request.Headers.TryGetValue("Host", out var h) && !string.IsNullOrWhiteSpace(h)
            ? h.Trim()
            : $"127.0.0.1:{_resolvedPort}";
        var baseOrigin = $"http://{hostHeader}";
        var queryPrefix = $"/x-nmos/query/{_queryApiVersion}/";
        var connPrefix = $"/x-nmos/connection/{_connectionApiVersion}/";

        if (method == "GET" && path.StartsWith(queryPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var resource = path[queryPrefix.Length..].TrimEnd('/');
            return resource.ToLowerInvariant() switch
            {
                "nodes" => JsonResponse(200, "OK", BuildNodesJson(baseOrigin)),
                "devices" => JsonResponse(200, "OK", BuildDevicesJson(baseOrigin)),
                "senders" => JsonResponse(200, "OK", BuildSendersJson(baseOrigin)),
                "receivers" => JsonResponse(200, "OK", BuildReceiversJson()),
                _ => JsonResponse(404, "Not Found", "{\"error\":\"Unknown IS-04 query resource.\"}")
            };
        }

        if (path.StartsWith(connPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var subPath = path[connPrefix.Length..].Trim('/');
            var segments = subPath.Split('/', StringSplitOptions.RemoveEmptyEntries);

            // single/senders/{id}/transportfile
            if (method == "GET" &&
                segments.Length == 4 &&
                segments[0].Equals("single", StringComparison.OrdinalIgnoreCase) &&
                segments[1].Equals("senders", StringComparison.OrdinalIgnoreCase) &&
                segments[3].Equals("transportfile", StringComparison.OrdinalIgnoreCase))
            {
                var senderId = Uri.UnescapeDataString(segments[2]);
                NmosSenderEntry? sender;
                lock (_stateLock)
                {
                    sender = _senders.FirstOrDefault(s => string.Equals(s.Id, senderId, StringComparison.Ordinal));
                }

                return sender is null
                    ? JsonResponse(404, "Not Found", $"{{\"error\":\"Sender '{senderId}' not found.\"}}")
                    : new HttpResponse(200, "OK", NmosConstants.SdpMediaType, BuildSdp(sender));
            }

            // single/receivers/{id}/{active|staged}
            if (segments.Length == 4 &&
                segments[0].Equals("single", StringComparison.OrdinalIgnoreCase) &&
                segments[1].Equals("receivers", StringComparison.OrdinalIgnoreCase))
            {
                var receiverId = Uri.UnescapeDataString(segments[2]);
                var endpoint = segments[3].ToLowerInvariant();

                if (method == "GET" && endpoint is "active" or "staged")
                {
                    lock (_stateLock)
                    {
                        if (!_connectionStatesByReceiverId.TryGetValue(receiverId, out var state))
                        {
                            return JsonResponse(404, "Not Found", $"{{\"error\":\"Receiver '{receiverId}' not found.\"}}");
                        }

                        return JsonResponse(200, "OK", JsonSerializer.Serialize(state, JsonOptions));
                    }
                }

                if (method == "PATCH" && endpoint == "staged")
                {
                    return HandlePatchReceiverStaged(receiverId, request.Body);
                }
            }
        }

        return JsonResponse(404, "Not Found", $"{{\"error\":\"Endpoint '{path}' not found.\"}}");
    }

    private HttpResponse HandlePatchReceiverStaged(string receiverId, string body)
    {
        if (Faults.ShouldInjectNak())
        {
            return JsonResponse(500, "Internal Server Error", "{\"error\":\"FaultInjector simulated IS-05 failure.\"}");
        }

        NmosReceiverStageRequest? stageRequest;
        try
        {
            stageRequest = JsonSerializer.Deserialize<NmosReceiverStageRequest>(body, JsonOptions);
        }
        catch (JsonException ex)
        {
            return JsonResponse(400, "Bad Request", $"{{\"error\":\"Invalid JSON: {EscapeJson(ex.Message)}\"}}");
        }

        if (stageRequest is null)
        {
            return JsonResponse(400, "Bad Request", "{\"error\":\"Request body cannot be empty.\"}");
        }

        lock (_stateLock)
        {
            var receiver = _receivers.FirstOrDefault(r => string.Equals(r.Id, receiverId, StringComparison.Ordinal));
            if (receiver is null)
            {
                return JsonResponse(404, "Not Found", $"{{\"error\":\"Receiver '{receiverId}' not found.\"}}");
            }

            if (stageRequest.SenderId is not null)
            {
                var sender = _senders.FirstOrDefault(s => string.Equals(s.Id, stageRequest.SenderId, StringComparison.Ordinal));
                if (sender is null)
                {
                    return JsonResponse(400, "Bad Request", $"{{\"error\":\"Sender '{stageRequest.SenderId}' not found.\"}}");
                }

                var masterEnable = stageRequest.MasterEnable ?? true;
                if (masterEnable)
                {
                    _routesByReceiverIndex[receiver.Index] = sender.Index;
                }
                else
                {
                    _routesByReceiverIndex.Remove(receiver.Index);
                }

                var updated = new NmosReceiverConnectionState(
                    Id: receiver.Id,
                    SenderId: sender.Id,
                    MasterEnable: masterEnable,
                    Activation: new NmosActivationResponse(
                        Mode: stageRequest.Activation?.Mode ?? NmosConstants.ActivationModeImmediate,
                        RequestedTime: stageRequest.Activation?.RequestedTime,
                        ActivationTime: BuildTaiTimestamp()),
                    TransportFile: stageRequest.TransportFile ?? new NmosTransportFile(BuildSdp(sender), NmosConstants.SdpMediaType),
                    TransportParams: stageRequest.TransportParams ?? []);
                _connectionStatesByReceiverId[receiver.Id] = updated;

                return JsonResponse(200, "OK", JsonSerializer.Serialize(updated, JsonOptions));
            }
            else
            {
                _routesByReceiverIndex.Remove(receiver.Index);
                var updated = new NmosReceiverConnectionState(
                    Id: receiver.Id,
                    SenderId: null,
                    MasterEnable: stageRequest.MasterEnable ?? false,
                    Activation: new NmosActivationResponse(
                        Mode: stageRequest.Activation?.Mode ?? NmosConstants.ActivationModeImmediate,
                        RequestedTime: stageRequest.Activation?.RequestedTime,
                        ActivationTime: BuildTaiTimestamp()),
                    TransportFile: stageRequest.TransportFile ?? new NmosTransportFile(null, null),
                    TransportParams: stageRequest.TransportParams ?? []);
                _connectionStatesByReceiverId[receiver.Id] = updated;

                return JsonResponse(200, "OK", JsonSerializer.Serialize(updated, JsonOptions));
            }
        }
    }

    private string BuildNodesJson(string baseOrigin)
    {
        var nodes = new[]
        {
            new NmosNode(
                Id: _nodeId,
                Version: BuildTaiTimestamp(),
                Label: _nodeLabel,
                Description: "BroadcastMonitor NMOS HTTP Simulator",
                Href: $"{baseOrigin}/",
                Hostname: "nmos-sim.local")
        };

        return JsonSerializer.Serialize(nodes, JsonOptions);
    }

    private string BuildDevicesJson(string baseOrigin)
    {
        lock (_stateLock)
        {
            var device = new NmosDevice(
                Id: _deviceId,
                Version: BuildTaiTimestamp(),
                Label: _deviceLabel,
                Description: "Simulated ST 2110 Gateway",
                Type: "urn:x-nmos:device:generic",
                NodeId: _nodeId,
                Senders: _senders.Select(s => s.Id).ToArray(),
                Receivers: _receivers.Select(r => r.Id).ToArray(),
                Controls:
                [
                    new NmosDeviceControl(
                        Href: $"{baseOrigin}/x-nmos/connection/{_connectionApiVersion}/",
                        Type: $"{NmosConstants.ConnectionControlTypePrefix}{_connectionApiVersion}",
                        Authorization: false)
                ]);

            return JsonSerializer.Serialize(new[] { device }, JsonOptions);
        }
    }

    private string BuildSendersJson(string baseOrigin)
    {
        lock (_stateLock)
        {
            var senders = _senders.Select(s => new NmosSender(
                Id: s.Id,
                Version: BuildTaiTimestamp(),
                Label: s.Label,
                Description: $"Simulated {s.Format}",
                FlowId: s.Id,
                Transport: "urn:x-nmos:transport:rtp.mcast",
                DeviceId: _deviceId,
                ManifestHref: $"{baseOrigin}/x-nmos/connection/{_connectionApiVersion}/single/senders/{s.Id}/transportfile",
                InterfaceBindings: ["eth0"],
                Subscription: new NmosSenderSubscription(null, Active: true),
                Format: s.Format)).ToArray();

            return JsonSerializer.Serialize(senders, JsonOptions);
        }
    }

    private string BuildReceiversJson()
    {
        lock (_stateLock)
        {
            var receivers = _receivers.Select(r =>
            {
                string? activeSenderId = null;
                var active = false;
                if (_routesByReceiverIndex.TryGetValue(r.Index, out var srcIndex) &&
                    srcIndex >= 0 && srcIndex < _senders.Count)
                {
                    activeSenderId = _senders[srcIndex].Id;
                    active = true;
                }

                return new NmosReceiver(
                    Id: r.Id,
                    Version: BuildTaiTimestamp(),
                    Label: r.Label,
                    Description: $"Simulated {r.Format}",
                    Format: r.Format,
                    Transport: "urn:x-nmos:transport:rtp.mcast",
                    DeviceId: _deviceId,
                    InterfaceBindings: ["eth0"],
                    Subscription: new NmosReceiverSubscription(activeSenderId, active));
            }).ToArray();

            return JsonSerializer.Serialize(receivers, JsonOptions);
        }
    }

    private static string BuildSdp(NmosSenderEntry sender) =>
        $"v=0\r\n" +
        $"o=- 1 1 IN IP4 10.0.0.10\r\n" +
        $"s={sender.Label}\r\n" +
        $"t=0 0\r\n" +
        $"m={(sender.Format.Contains("audio", StringComparison.OrdinalIgnoreCase) ? "audio" : "video")} {sender.Port} RTP/AVP 96\r\n" +
        $"c=IN IP4 {sender.MulticastIp}/32\r\n" +
        $"a=source-filter:incl IN IP4 {sender.MulticastIp} 10.0.0.10\r\n";

    private static async Task<HttpRequest?> ReadHttpRequestAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        var buffer = new byte[4096];
        using var accumulated = new MemoryStream();
        var headerEndIndex = -1;

        while (headerEndIndex < 0)
        {
            var read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return null;
            }

            accumulated.Write(buffer, 0, read);
            headerEndIndex = FindHeaderEnd(accumulated.GetBuffer(), (int)accumulated.Length);
            if (accumulated.Length > 65536 && headerEndIndex < 0)
            {
                return null;
            }
        }

        var totalBytes = accumulated.GetBuffer();
        var totalLength = (int)accumulated.Length;
        var headerText = Encoding.ASCII.GetString(totalBytes, 0, headerEndIndex);
        var lines = headerText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0)
        {
            return null;
        }

        var requestParts = lines[0].Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        if (requestParts.Length < 2)
        {
            return null;
        }

        var method = requestParts[0];
        var rawTarget = requestParts[1];
        var queryIdx = rawTarget.IndexOf('?');
        var path = queryIdx >= 0 ? rawTarget[..queryIdx] : rawTarget;

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 1; i < lines.Length; i++)
        {
            var colon = lines[i].IndexOf(':');
            if (colon > 0)
            {
                headers[lines[i][..colon].Trim()] = lines[i][(colon + 1)..].Trim();
            }
        }

        var contentLength = 0;
        if (headers.TryGetValue("Content-Length", out var lenRaw))
        {
            int.TryParse(lenRaw, out contentLength);
        }

        var bodyStart = headerEndIndex + 4;
        var bodyBytesAlreadyRead = totalLength - bodyStart;

        using var bodyStream = new MemoryStream();
        if (bodyBytesAlreadyRead > 0)
        {
            bodyStream.Write(totalBytes, bodyStart, Math.Min(bodyBytesAlreadyRead, contentLength > 0 ? contentLength : bodyBytesAlreadyRead));
        }

        while (bodyStream.Length < contentLength)
        {
            var remaining = contentLength - (int)bodyStream.Length;
            var toRead = Math.Min(buffer.Length, remaining);
            var read = await stream.ReadAsync(buffer.AsMemory(0, toRead), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            bodyStream.Write(buffer, 0, read);
        }

        var body = bodyStream.Length > 0
            ? Encoding.UTF8.GetString(bodyStream.GetBuffer(), 0, (int)bodyStream.Length)
            : string.Empty;

        return new HttpRequest(method, path, headers, body);
    }

    private static int FindHeaderEnd(byte[] buffer, int length)
    {
        for (var i = 0; i <= length - 4; i++)
        {
            if (buffer[i] == (byte)'\r' &&
                buffer[i + 1] == (byte)'\n' &&
                buffer[i + 2] == (byte)'\r' &&
                buffer[i + 3] == (byte)'\n')
            {
                return i;
            }
        }

        return -1;
    }

    private static byte[] FormatHttpResponse(HttpResponse response)
    {
        var bodyBytes = Encoding.UTF8.GetBytes(response.Body);
        var header =
            $"HTTP/1.1 {response.StatusCode} {response.ReasonPhrase}\r\n" +
            $"Content-Type: {response.ContentType}\r\n" +
            $"Content-Length: {bodyBytes.Length}\r\n" +
            "Connection: close\r\n\r\n";

        var headerBytes = Encoding.ASCII.GetBytes(header);
        var full = new byte[headerBytes.Length + bodyBytes.Length];
        Buffer.BlockCopy(headerBytes, 0, full, 0, headerBytes.Length);
        Buffer.BlockCopy(bodyBytes, 0, full, headerBytes.Length, bodyBytes.Length);
        return full;
    }

    private static HttpResponse JsonResponse(int statusCode, string reasonPhrase, string json) =>
        new(statusCode, reasonPhrase, "application/json", json);

    private static string BuildSenderId(int number) => $"30000000-0000-4000-8000-{number:D12}";
    private static string BuildReceiverId(int number) => $"40000000-0000-4000-8000-{number:D12}";

    private static string BuildTaiTimestamp()
    {
        var now = DateTimeOffset.UtcNow;
        var nanos = (now.Ticks % TimeSpan.TicksPerSecond) * 100;
        return $"{now.ToUnixTimeSeconds()}:{nanos:D9}";
    }

    private static string NormalizeVersion(string? version, string fallback)
    {
        if (string.IsNullOrWhiteSpace(version))
        {
            return fallback;
        }

        var trimmed = version.Trim().Trim('/');
        return trimmed.StartsWith('v') || trimmed.StartsWith('V')
            ? "v" + trimmed[1..]
            : "v" + trimmed;
    }

    private static string EscapeJson(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);

    private sealed record NmosSenderEntry(int Index, string Id, string Label, string Format, string MulticastIp, int Port);
    private sealed record NmosReceiverEntry(int Index, string Id, string Label, string Format);
    private sealed record HttpRequest(string Method, string Path, IReadOnlyDictionary<string, string> Headers, string Body);
    private sealed record HttpResponse(int StatusCode, string ReasonPhrase, string ContentType, string Body);
}
