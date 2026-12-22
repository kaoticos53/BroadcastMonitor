using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Broadcast.Simulators;

/// <summary>
/// Optional lightweight HTTP/1.1 control server over TcpListener (no HttpListener ACL issues on Windows)
/// allowing external tools/UI to inspect simulator status and toggle FaultInjector rules at runtime.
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
                var (method, path, body) = await ReadHttpRequestAsync(stream, cancellationToken).ConfigureAwait(false);
                if (string.IsNullOrEmpty(method)) return;

                if (string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(path, "/control/status", StringComparison.OrdinalIgnoreCase))
                {
                    var snapshot = manager.Instances.Select(i => new
                    {
                        id = i.Id,
                        protocol = i.Protocol.ToString(),
                        port = i.Port,
                        isListening = i.IsListening,
                        connectedClientCount = i.ConnectedClientCount,
                        extraLatencyMs = i.ExtraLatencyMs,
                        summary = i.GetStatusSummary()
                    }).ToArray();

                    await WriteJsonAsync(stream, 200, "OK", snapshot, cancellationToken).ConfigureAwait(false);
                    return;
                }

                if (string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(path, "/control/faults", StringComparison.OrdinalIgnoreCase))
                {
                    await HandleFaultAsync(stream, body, cancellationToken).ConfigureAwait(false);
                    return;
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

            case "clear":
            {
                if (!manager.TrySetLatency(deviceId, 0, out _))
                {
                    await WriteJsonAsync(stream, 404, "Not Found", new { error = $"Device '{deviceId}' not found." }, cancellationToken).ConfigureAwait(false);
                    return;
                }
                await manager.ResumeDeviceAsync(deviceId, cancellationToken).ConfigureAwait(false);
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

    private static async Task<(string Method, string Path, string Body)> ReadHttpRequestAsync(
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

        if (headerEnd < 0) return (string.Empty, string.Empty, string.Empty);

        var headerText = Encoding.ASCII.GetString(buffer, 0, headerEnd);
        var lines = headerText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0) return (string.Empty, string.Empty, string.Empty);

        var parts = lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return (string.Empty, string.Empty, string.Empty);

        var method = parts[0];
        var path = parts[1].Split('?', 2)[0];

        var contentLength = 0;
        var isChunked = false;
        for (var i = 1; i < lines.Length; i++)
        {
            if (lines[i].StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(lines[i].Substring(15).Trim(), out var parsed))
            {
                contentLength = Math.Clamp(parsed, 0, 65536);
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
                if (rawBody.Length > 65536) break;
            }

            return (method, path, DecodeChunkedBody(rawBody.ToArray()));
        }

        if (contentLength <= 0)
        {
            return (method, path, string.Empty);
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

        return (method, path, Encoding.UTF8.GetString(bodyBuffer, 0, copied));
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

        await stream.WriteAsync(headers, cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(jsonBytes, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private sealed record ControlFaultRequest(
        string? DeviceId,
        string? FaultType,
        int? LatencyMs = null,
        int? InputIndex = null);
}
