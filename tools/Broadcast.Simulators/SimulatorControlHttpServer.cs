using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Broadcast.Simulators.Profiles;

namespace Broadcast.Simulators;

/// <summary>
/// Lightweight HTTP/1.1 control server over TcpListener (no HttpListener ACL issues on Windows)
/// allowing external tools/UI to manage simulator instances, inspect Wire Logs, internal state,
/// execute front-panel actions, and toggle FaultInjector rules at runtime.
/// </summary>
public sealed class SimulatorControlHttpServer(
    SimulatorHostManager manager,
    int port = 8099,
    IPAddress? bindAddress = null) : IAsyncDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly IPAddress _bindAddress = bindAddress ?? IPAddress.Loopback;
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _acceptLoop;
    private int _resolvedPort = port;

    public int Port => _resolvedPort;

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (_listener is not null) return Task.CompletedTask;

        var listener = new TcpListener(_bindAddress, _resolvedPort);
        listener.Start();
        _resolvedPort = ((IPEndPoint)listener.LocalEndpoint).Port;
        _listener = listener;
        _cts = new CancellationTokenSource();
        _acceptLoop = Task.Run(() => AcceptLoopAsync(listener, _cts.Token), CancellationToken.None);
        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        var cts = Interlocked.Exchange(ref _cts, null);
        if (cts is not null)
        {
            await cts.CancelAsync().ConfigureAwait(false);
        }

        _listener?.Stop();
        _listener = null;

        if (_acceptLoop is not null)
        {
            try { await _acceptLoop.ConfigureAwait(false); } catch (OperationCanceledException) { }
            _acceptLoop = null;
        }

        cts?.Dispose();
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            TcpClient? client = null;
            try
            {
                client = await listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
                client.NoDelay = true;
                _ = Task.Run(() => HandleClientAsync(client, cancellationToken), CancellationToken.None);
            }
            catch (OperationCanceledException)
            {
                client?.Dispose();
                break;
            }
            catch (ObjectDisposedException)
            {
                client?.Dispose();
                break;
            }
            catch (SocketException)
            {
                client?.Dispose();
                if (cancellationToken.IsCancellationRequested) break;
            }
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken cancellationToken)
    {
        using (client)
        await using (var stream = client.GetStream())
        {
            try
            {
                var (method, path, query, body) = await ReadHttpRequestAsync(stream, cancellationToken).ConfigureAwait(false);
                if (string.IsNullOrEmpty(method)) return;

                if (string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase) &&
                    (string.Equals(path, "/", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(path, "/index.html", StringComparison.OrdinalIgnoreCase)))
                {
                    var html = BuildStatusHtml();
                    await WriteHtmlAsync(stream, 200, "OK", html, cancellationToken).ConfigureAwait(false);
                    return;
                }

                if (string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(path, "/control/status", StringComparison.OrdinalIgnoreCase))
                {
                    var snapshot = manager.Instances.Select(ToStatusDto).ToArray();
                    await WriteJsonAsync(stream, 200, "OK", snapshot, cancellationToken).ConfigureAwait(false);
                    return;
                }

                if (string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(path, "/control/faults", StringComparison.OrdinalIgnoreCase))
                {
                    await HandleFaultAsync(stream, body, cancellationToken).ConfigureAwait(false);
                    return;
                }

                if (string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(path, "/control/instances", StringComparison.OrdinalIgnoreCase))
                {
                    await HandleCreateInstanceAsync(stream, body, cancellationToken).ConfigureAwait(false);
                    return;
                }

                // /control/instances/{id}[/{sub}]
                const string instancesPrefix = "/control/instances/";
                if (path.StartsWith(instancesPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    var remainder = path[instancesPrefix.Length..].TrimEnd('/');
                    var segments = remainder.Split('/', StringSplitOptions.RemoveEmptyEntries);
                    if (segments.Length >= 1)
                    {
                        var id = Uri.UnescapeDataString(segments[0]);
                        var sub = segments.Length >= 2 ? segments[1].ToLowerInvariant() : string.Empty;

                        if (segments.Length == 1 && string.Equals(method, "DELETE", StringComparison.OrdinalIgnoreCase))
                        {
                            var removed = await manager.RemoveInstanceAsync(id, cancellationToken).ConfigureAwait(false);
                            if (!removed)
                            {
                                await WriteJsonAsync(stream, 404, "Not Found", new { error = $"Instance '{id}' not found." }, cancellationToken).ConfigureAwait(false);
                                return;
                            }

                            await WriteNoContentAsync(stream, cancellationToken).ConfigureAwait(false);
                            return;
                        }

                        if (segments.Length == 2 && sub == "wire-log")
                        {
                            var inst = manager.GetInstance(id);
                            if (inst is null)
                            {
                                await WriteJsonAsync(stream, 404, "Not Found", new { error = $"Instance '{id}' not found." }, cancellationToken).ConfigureAwait(false);
                                return;
                            }

                            if (string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
                            {
                                var sinceSeq = long.TryParse(query.GetValueOrDefault("sinceSeq"), out var s) ? s : 0;
                                var limit = int.TryParse(query.GetValueOrDefault("limit"), out var l) ? l : 100;
                                var entries = inst.WireLog.GetEntries(sinceSeq, limit);
                                await WriteJsonAsync(stream, 200, "OK", new
                                {
                                    instanceId = inst.Id,
                                    latestSeq = inst.WireLog.LatestSeq,
                                    entries
                                }, cancellationToken).ConfigureAwait(false);
                                return;
                            }

                            if (string.Equals(method, "DELETE", StringComparison.OrdinalIgnoreCase))
                            {
                                inst.WireLog.Clear();
                                await WriteNoContentAsync(stream, cancellationToken).ConfigureAwait(false);
                                return;
                            }
                        }

                        if (segments.Length == 2 && sub == "state" && string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
                        {
                            var inst = manager.GetInstance(id);
                            if (inst is null)
                            {
                                await WriteJsonAsync(stream, 404, "Not Found", new { error = $"Instance '{id}' not found." }, cancellationToken).ConfigureAwait(false);
                                return;
                            }

                            await WriteJsonAsync(stream, 200, "OK", inst.GetStateSnapshot(), cancellationToken).ConfigureAwait(false);
                            return;
                        }

                        if (segments.Length == 2 && sub == "action" && string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                        {
                            await HandleActionAsync(stream, id, body, cancellationToken).ConfigureAwait(false);
                            return;
                        }
                    }
                }

                await WriteJsonAsync(stream, 404, "Not Found", new { error = $"Unknown route '{method} {path}'." }, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Shutdown.
            }
            catch (Exception ex)
            {
                try
                {
                    await WriteJsonAsync(stream, 500, "Internal Server Error", new { error = ex.Message }, CancellationToken.None).ConfigureAwait(false);
                }
                catch
                {
                    // Client disconnected.
                }
            }
        }
    }

    private async Task HandleCreateInstanceAsync(NetworkStream stream, string body, CancellationToken cancellationToken)
    {
        CreateInstanceRequest? req;
        try
        {
            req = JsonSerializer.Deserialize<CreateInstanceRequest>(body, JsonOptions);
        }
        catch (JsonException ex)
        {
            await WriteJsonAsync(stream, 400, "Bad Request", new { error = ex.Message }, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (req is null || string.IsNullOrWhiteSpace(req.Id) || string.IsNullOrWhiteSpace(req.Protocol))
        {
            await WriteJsonAsync(stream, 400, "Bad Request", new { error = "id and protocol are required." }, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (!Enum.TryParse<SimulatorProtocol>(req.Protocol.Trim(), ignoreCase: true, out var protocol))
        {
            await WriteJsonAsync(stream, 400, "Bad Request", new { error = $"Unsupported protocol '{req.Protocol}'." }, cancellationToken).ConfigureAwait(false);
            return;
        }

        var result = await manager.AddOrReplaceInstanceAsync(
            new SimulatorInstanceSpec(
                Id: req.Id.Trim(),
                Protocol: protocol,
                BindAddress: req.BindAddress,
                Port: req.Port ?? 0,
                Options: req.Options,
                Faults: req.Faults),
            cancellationToken).ConfigureAwait(false);

        switch (result.Outcome)
        {
            case AddInstanceOutcome.Created:
                await WriteJsonAsync(stream, 201, "Created", ToStatusDto(result.Instance!), cancellationToken).ConfigureAwait(false);
                return;
            case AddInstanceOutcome.Updated:
                await WriteJsonAsync(stream, 200, "OK", ToStatusDto(result.Instance!), cancellationToken).ConfigureAwait(false);
                return;
            case AddInstanceOutcome.Conflict:
                await WriteJsonAsync(stream, 409, "Conflict", new { error = result.Error }, cancellationToken).ConfigureAwait(false);
                return;
            default:
                await WriteJsonAsync(stream, 400, "Bad Request", new { error = result.Error }, cancellationToken).ConfigureAwait(false);
                return;
        }
    }

    private async Task HandleActionAsync(NetworkStream stream, string id, string body, CancellationToken cancellationToken)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
        }
        catch (JsonException ex)
        {
            await WriteJsonAsync(stream, 400, "Bad Request", new { error = ex.Message }, cancellationToken).ConfigureAwait(false);
            return;
        }

        using (doc)
        {
            var result = await manager.ExecuteActionAsync(id, doc.RootElement, cancellationToken).ConfigureAwait(false);
            if (!result.Found)
            {
                await WriteJsonAsync(stream, 404, "Not Found", new { error = result.Message }, cancellationToken).ConfigureAwait(false);
                return;
            }

            if (!result.Ok)
            {
                await WriteJsonAsync(stream, 400, "Bad Request", new { error = result.Message }, cancellationToken).ConfigureAwait(false);
                return;
            }

            await WriteJsonAsync(stream, 200, "OK", new { ok = true, message = result.Message, data = result.Data }, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task HandleFaultAsync(NetworkStream stream, string body, CancellationToken cancellationToken)
    {
        ControlFaultRequest? req;
        try
        {
            req = JsonSerializer.Deserialize<ControlFaultRequest>(body, JsonOptions);
        }
        catch (JsonException ex)
        {
            await WriteJsonAsync(stream, 400, "Bad Request", new { error = ex.Message }, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (req is null || string.IsNullOrWhiteSpace(req.DeviceId) || string.IsNullOrWhiteSpace(req.FaultType))
        {
            await WriteJsonAsync(stream, 400, "Bad Request", new { error = "deviceId and faultType are required." }, cancellationToken).ConfigureAwait(false);
            return;
        }

        var deviceId = req.DeviceId.Trim();
        var faultType = req.FaultType.Trim().ToLowerInvariant();

        switch (faultType)
        {
            case "drop_connection":
            {
                var ok = await manager.DropDeviceAsync(deviceId, cancellationToken).ConfigureAwait(false);
                if (!ok) { await WriteJsonAsync(stream, 404, "Not Found", new { error = $"Device '{deviceId}' not found." }, cancellationToken).ConfigureAwait(false); return; }
                await WriteJsonAsync(stream, 200, "OK", new { ok = true, message = $"Dropped connection on '{deviceId}'." }, cancellationToken).ConfigureAwait(false);
                return;
            }

            case "resume":
            {
                var ok = await manager.ResumeDeviceAsync(deviceId, cancellationToken).ConfigureAwait(false);
                if (!ok) { await WriteJsonAsync(stream, 404, "Not Found", new { error = $"Device '{deviceId}' not found." }, cancellationToken).ConfigureAwait(false); return; }
                await WriteJsonAsync(stream, 200, "OK", new { ok = true, message = $"Resumed listener on '{deviceId}'." }, cancellationToken).ConfigureAwait(false);
                return;
            }

            case "latency":
            {
                var delayMs = Math.Max(0, req.LatencyMs ?? 400);
                if (!manager.TrySetLatency(deviceId, delayMs, out var applied))
                {
                    await WriteJsonAsync(stream, 404, "Not Found", new { error = $"Device '{deviceId}' not found." }, cancellationToken).ConfigureAwait(false);
                    return;
                }
                await WriteJsonAsync(stream, 200, "OK", new { ok = true, extraLatencyMs = applied, message = $"Set extra latency on '{deviceId}' to {applied}ms." }, cancellationToken).ConfigureAwait(false);
                return;
            }

            case "force_nak":
            {
                var enabled = req.Enabled ?? true;
                if (!manager.TrySetForceNak(deviceId, enabled))
                {
                    await WriteJsonAsync(stream, 404, "Not Found", new { error = $"Device '{deviceId}' not found." }, cancellationToken).ConfigureAwait(false);
                    return;
                }
                await WriteJsonAsync(stream, 200, "OK", new { ok = true, forceNak = enabled, message = $"Set forceNak on '{deviceId}' to {enabled}." }, cancellationToken).ConfigureAwait(false);
                return;
            }

            case "timeout_no_ack":
            {
                var enabled = req.Enabled ?? true;
                if (!manager.TrySetTimeoutNoAck(deviceId, enabled))
                {
                    await WriteJsonAsync(stream, 404, "Not Found", new { error = $"Device '{deviceId}' not found." }, cancellationToken).ConfigureAwait(false);
                    return;
                }
                await WriteJsonAsync(stream, 200, "OK", new { ok = true, timeoutNoAck = enabled, message = $"Set timeoutNoAck on '{deviceId}' to {enabled}." }, cancellationToken).ConfigureAwait(false);
                return;
            }

            case "packet_loss":
            {
                var percent = Math.Clamp(req.Percent ?? 0, 0, 100);
                if (!manager.TrySetPacketLoss(deviceId, percent, out var applied))
                {
                    await WriteJsonAsync(stream, 404, "Not Found", new { error = $"Device '{deviceId}' not found." }, cancellationToken).ConfigureAwait(false);
                    return;
                }
                await WriteJsonAsync(stream, 200, "OK", new { ok = true, packetLossPercent = applied, message = $"Set packetLossPercent on '{deviceId}' to {applied}%." }, cancellationToken).ConfigureAwait(false);
                return;
            }

            case "clear":
            {
                var ok = await manager.ClearFaultsAsync(deviceId, cancellationToken).ConfigureAwait(false);
                if (!ok)
                {
                    await WriteJsonAsync(stream, 404, "Not Found", new { error = $"Device '{deviceId}' not found." }, cancellationToken).ConfigureAwait(false);
                    return;
                }
                await WriteJsonAsync(stream, 200, "OK", new { ok = true, message = $"Cleared faults on '{deviceId}'." }, cancellationToken).ConfigureAwait(false);
                return;
            }

            case "signal_loss":
            {
                var (found, status) = await manager.ToggleSignalLossAsync(deviceId, req.InputIndex ?? 0, cancellationToken).ConfigureAwait(false);
                if (!found) { await WriteJsonAsync(stream, 404, "Not Found", new { error = $"Device '{deviceId}' not found." }, cancellationToken).ConfigureAwait(false); return; }
                await WriteJsonAsync(stream, 200, "OK", new { ok = true, status, message = $"Toggled signal loss on '{deviceId}' -> {status}." }, cancellationToken).ConfigureAwait(false);
                return;
            }

            default:
                await WriteJsonAsync(stream, 400, "Bad Request", new { error = $"Unsupported faultType '{req.FaultType}'." }, cancellationToken).ConfigureAwait(false);
                return;
        }
    }

    private static object ToStatusDto(SimulatorHostManager.IManagedSimulator i) => new
    {
        id = i.Id,
        protocol = i.Protocol.ToString(),
        bindAddress = i.BindAddress,
        port = i.Port,
        isListening = i.IsListening,
        connectedClientCount = i.ConnectedClientCount,
        extraLatencyMs = i.ExtraLatencyMs,
        forceNak = i.Faults.ForceNak,
        timeoutNoAck = i.Faults.TimeoutNoAck,
        packetLossPercent = i.Faults.PacketLossPercent,
        summary = i.GetStatusSummary()
    };

    private static async Task<(string Method, string Path, Dictionary<string, string> Query, string Body)> ReadHttpRequestAsync(
        NetworkStream stream,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[16384];
        var total = 0;
        var headerEnd = -1;

        while (total < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(total), cancellationToken).ConfigureAwait(false);
            if (read == 0) break;
            total += read;

            headerEnd = IndexOfHeaderEnd(buffer.AsSpan(0, total));
            if (headerEnd >= 0) break;
        }

        if (headerEnd < 0) return (string.Empty, string.Empty, new Dictionary<string, string>(), string.Empty);

        var headerText = Encoding.ASCII.GetString(buffer, 0, headerEnd);
        var lines = headerText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0) return (string.Empty, string.Empty, new Dictionary<string, string>(), string.Empty);

        var parts = lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return (string.Empty, string.Empty, new Dictionary<string, string>(), string.Empty);

        var method = parts[0];
        var targetParts = parts[1].Split('?', 2);
        var path = targetParts[0];
        var query = ParseQueryString(targetParts.Length == 2 ? targetParts[1] : string.Empty);

        var contentLength = 0;
        var isChunked = false;
        for (var i = 1; i < lines.Length; i++)
        {
            if (lines[i].StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(lines[i].Substring(15).Trim(), out var parsed))
            {
                contentLength = Math.Clamp(parsed, 0, 131072);
            }
            else if (lines[i].StartsWith("Transfer-Encoding:", StringComparison.OrdinalIgnoreCase) &&
                     lines[i].Contains("chunked", StringComparison.OrdinalIgnoreCase))
            {
                isChunked = true;
            }
        }

        var bodyStart = headerEnd + 4;
        var bodyBytesAlreadyRead = total - bodyStart;

        if (isChunked)
        {
            using var rawBody = new MemoryStream();
            if (bodyBytesAlreadyRead > 0)
            {
                rawBody.Write(buffer, bodyStart, bodyBytesAlreadyRead);
            }

            while (!HasChunkedTerminator(rawBody.GetBuffer().AsSpan(0, (int)rawBody.Length)))
            {
                var chunkBuf = new byte[4096];
                var read = await stream.ReadAsync(chunkBuf, cancellationToken).ConfigureAwait(false);
                if (read == 0) break;
                rawBody.Write(chunkBuf, 0, read);
                if (rawBody.Length > 131072) break;
            }

            return (method, path, query, DecodeChunkedBody(rawBody.ToArray()));
        }

        if (contentLength <= 0)
        {
            return (method, path, query, string.Empty);
        }

        var bodyBuffer = new byte[contentLength];
        var copied = Math.Min(bodyBytesAlreadyRead, contentLength);
        if (copied > 0)
        {
            Buffer.BlockCopy(buffer, bodyStart, bodyBuffer, 0, copied);
        }

        while (copied < contentLength)
        {
            var read = await stream.ReadAsync(bodyBuffer.AsMemory(copied), cancellationToken).ConfigureAwait(false);
            if (read == 0) break;
            copied += read;
        }

        return (method, path, query, Encoding.UTF8.GetString(bodyBuffer, 0, copied));
    }

    private static Dictionary<string, string> ParseQueryString(string rawQuery)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(rawQuery)) return result;

        foreach (var pair in rawQuery.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = pair.Split('=', 2);
            var key = Uri.UnescapeDataString(kv[0]);
            var val = kv.Length == 2 ? Uri.UnescapeDataString(kv[1]) : string.Empty;
            result[key] = val;
        }

        return result;
    }

    private static bool HasChunkedTerminator(ReadOnlySpan<byte> span)
    {
        ReadOnlySpan<byte> end = "0\r\n\r\n"u8;
        return span.IndexOf(end) >= 0;
    }

    private static string DecodeChunkedBody(byte[] raw)
    {
        using var output = new MemoryStream();
        var pos = 0;
        while (pos < raw.Length)
        {
            var lineEnd = -1;
            for (var i = pos; i < raw.Length - 1; i++)
            {
                if (raw[i] == '\r' && raw[i + 1] == '\n')
                {
                    lineEnd = i;
                    break;
                }
            }
            if (lineEnd < 0) break;

            var sizeHex = Encoding.ASCII.GetString(raw, pos, lineEnd - pos).Split(';', 2)[0].Trim();
            if (!int.TryParse(sizeHex, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var size) || size <= 0)
            {
                break;
            }

            var dataStart = lineEnd + 2;
            if (dataStart + size > raw.Length) break;
            output.Write(raw, dataStart, size);
            pos = dataStart + size + 2;
        }

        return Encoding.UTF8.GetString(output.ToArray());
    }

    private static int IndexOfHeaderEnd(ReadOnlySpan<byte> span)
    {
        for (var i = 0; i <= span.Length - 4; i++)
        {
            if (span[i] == '\r' && span[i + 1] == '\n' && span[i + 2] == '\r' && span[i + 3] == '\n')
            {
                return i;
            }
        }
        return -1;
    }

    private string BuildStatusHtml()
    {
        var instances = manager.Instances;
        var rows = new StringBuilder();
        foreach (var inst in instances)
        {
            rows.Append("<tr>");
            rows.Append($"<td><code>{WebUtility.HtmlEncode(inst.Id)}</code></td>");
            rows.Append($"<td>{WebUtility.HtmlEncode(inst.Protocol.ToString())}</td>");
            rows.Append($"<td><code>{WebUtility.HtmlEncode(inst.BindAddress)}:{inst.Port}</code></td>");
            rows.Append($"<td>{inst.ConnectedClientCount}</td>");
            rows.Append($"<td>{WebUtility.HtmlEncode(inst.GetStatusSummary())}</td>");
            rows.Append("</tr>");
        }

        var tableBody = instances.Count == 0
            ? "<tr><td colspan=\"5\" style=\"color:#8b949e;text-align:center\">No active simulator instances yet.</td></tr>"
            : rows.ToString();

        return $$"""
            <!doctype html>
            <html lang="en">
            <head>
              <meta charset="utf-8">
              <title>Broadcast.Simulators Control Daemon</title>
              <style>
                body { font-family: system-ui, sans-serif; background: #0d1117; color: #e6edf3; margin: 2rem auto; max-width: 960px; padding: 0 1rem; }
                h1 { font-size: 1.4rem; margin: 0 0 0.4rem; }
                p { color: #8b949e; margin: 0 0 1.25rem; }
                .actions { display: flex; gap: 0.75rem; margin-bottom: 1.5rem; flex-wrap: wrap; }
                a.btn { display: inline-block; padding: 0.5rem 0.9rem; border-radius: 6px; text-decoration: none; font-weight: 600; font-size: 0.9rem; }
                a.primary { background: #1f6feb; color: #fff; }
                a.secondary { background: #21262d; color: #e6edf3; border: 1px solid #30363d; }
                table { width: 100%; border-collapse: collapse; background: #161b22; border: 1px solid #30363d; border-radius: 6px; overflow: hidden; }
                th, td { padding: 0.6rem 0.75rem; border-bottom: 1px solid #21262d; text-align: left; font-size: 0.88rem; }
                th { background: #1c2128; color: #8b949e; font-weight: 600; }
                code { font-family: ui-monospace, Consolas, monospace; font-size: 0.85em; }
              </style>
            </head>
            <body>
              <h1>Broadcast.Simulators Control Daemon</h1>
              <p>This port serves the internal HTTP control API. Use the Simulator Bench web UI to operate front panels, inject faults, and inspect Wire Logs.</p>
              <div class="actions">
                <a class="btn primary" href="http://localhost:5173/?view=simulators">Open Simulator Bench UI</a>
                <a class="btn secondary" href="/control/status">View JSON Status (/control/status)</a>
              </div>
              <table>
                <thead>
                  <tr><th>ID</th><th>Protocol</th><th>Endpoint</th><th>Clients</th><th>Summary</th></tr>
                </thead>
                <tbody>
                  {{tableBody}}
                </tbody>
              </table>
            </body>
            </html>
            """;
    }

    private static async Task WriteHtmlAsync(
        NetworkStream stream,
        int statusCode,
        string reason,
        string html,
        CancellationToken cancellationToken)
    {
        var bodyBytes = Encoding.UTF8.GetBytes(html);
        var headers = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {statusCode} {reason}\r\n" +
            "Content-Type: text/html; charset=utf-8\r\n" +
            "Transfer-Encoding: chunked\r\n" +
            "Connection: close\r\n\r\n");
        var chunkHeader = Encoding.ASCII.GetBytes($"{bodyBytes.Length:X}\r\n");
        var chunkFooter = "\r\n0\r\n\r\n"u8.ToArray();

        var combined = new byte[headers.Length + chunkHeader.Length + bodyBytes.Length + chunkFooter.Length];
        var offset = 0;
        Buffer.BlockCopy(headers, 0, combined, offset, headers.Length);
        offset += headers.Length;
        Buffer.BlockCopy(chunkHeader, 0, combined, offset, chunkHeader.Length);
        offset += chunkHeader.Length;
        Buffer.BlockCopy(bodyBytes, 0, combined, offset, bodyBytes.Length);
        offset += bodyBytes.Length;
        Buffer.BlockCopy(chunkFooter, 0, combined, offset, chunkFooter.Length);

        await stream.WriteAsync(combined, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task WriteJsonAsync(
        NetworkStream stream,
        int statusCode,
        string reason,
        object payload,
        CancellationToken cancellationToken)
    {
        var jsonBytes = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOptions);
        var headers = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {statusCode} {reason}\r\n" +
            "Content-Type: application/json\r\n" +
            $"Content-Length: {jsonBytes.Length}\r\n" +
            "Connection: close\r\n\r\n");

        var combined = new byte[headers.Length + jsonBytes.Length];
        Buffer.BlockCopy(headers, 0, combined, 0, headers.Length);
        Buffer.BlockCopy(jsonBytes, 0, combined, headers.Length, jsonBytes.Length);
        await stream.WriteAsync(combined, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task WriteNoContentAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        var headers = Encoding.ASCII.GetBytes("HTTP/1.1 204 No Content\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(headers, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private sealed record CreateInstanceRequest(
        string? Id,
        string? Protocol,
        string? BindAddress = null,
        int? Port = null,
        JsonElement? Options = null,
        FaultInjectionOptions? Faults = null);

    private sealed record ControlFaultRequest(
        string? DeviceId,
        string? FaultType,
        int? LatencyMs = null,
        int? InputIndex = null,
        bool? Enabled = null,
        int? Percent = null);
}
