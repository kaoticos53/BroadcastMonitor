using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Serialization;
using Broadcast.Contracts;
using Broadcast.Core;
using Broadcast.Transports;

namespace Broadcast.Infrastructure.Simulators;

public sealed class HttpSimulatorDaemonClient : ISimulatorDaemonClient, IAsyncDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly IHttpRestTransport _transport;
    private readonly bool _ownsTransport;
    private readonly SemaphoreSlim _connectLock = new(1, 1);
    private bool _connected;

    public HttpSimulatorDaemonClient(SimulatorDaemonOptions options)
        : this(CreateTransport(options), ownsTransport: true)
    {
    }

    public HttpSimulatorDaemonClient(IHttpRestTransport transport, bool ownsTransport = false)
    {
        ArgumentNullException.ThrowIfNull(transport);
        _transport = transport;
        _ownsTransport = ownsTransport;
    }

    public async Task<SimulatorDaemonStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await EnsureConnectedAsync(cancellationToken).ConfigureAwait(false);
            var response = await _transport.GetAsync("/control/status", cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return new SimulatorDaemonStatus(false, [], $"Daemon returned HTTP {response.StatusCode}.");
            }

            var instances = JsonSerializer.Deserialize<List<SimulatorDaemonInstanceDto>>(response.Body, JsonOptions) ?? [];
            return new SimulatorDaemonStatus(true, instances);
        }
        catch (Exception ex) when (IsDaemonOfflineException(ex))
        {
            return new SimulatorDaemonStatus(false, [], ex.Message);
        }
    }

    public async Task<SimulatorProvisionResult> EnsureInstanceAsync(
        SimulatorProvisionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        try
        {
            await EnsureConnectedAsync(cancellationToken).ConfigureAwait(false);

            JsonElement? optionsElement = null;
            if (!string.IsNullOrWhiteSpace(request.OptionsJson))
            {
                using var doc = JsonDocument.Parse(request.OptionsJson);
                optionsElement = doc.RootElement.Clone();
            }

            var payload = JsonSerializer.Serialize(new
            {
                id = request.Id,
                protocol = request.Protocol,
                bindAddress = request.BindAddress,
                port = request.Port,
                options = optionsElement
            }, JsonOptions);

            var response = await _transport.PostAsync("/control/instances", payload, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return new SimulatorProvisionResult(false, null, ExtractError(response.Body) ?? $"HTTP {response.StatusCode}");
            }

            var instance = JsonSerializer.Deserialize<SimulatorDaemonInstanceDto>(response.Body, JsonOptions);
            return new SimulatorProvisionResult(true, instance);
        }
        catch (Exception ex) when (IsDaemonOfflineException(ex))
        {
            return new SimulatorProvisionResult(false, null, ex.Message, DaemonOffline: true);
        }
    }

    public async Task<SimulatorOperationResult> RemoveInstanceAsync(
        string deviceId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);

        try
        {
            await EnsureConnectedAsync(cancellationToken).ConfigureAwait(false);
            var response = await _transport.SendAsync(
                "DELETE",
                $"/control/instances/{Uri.EscapeDataString(deviceId)}",
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (response.StatusCode == 404)
            {
                return new SimulatorOperationResult(true, "Not present", NotFound: true);
            }

            return response.IsSuccessStatusCode
                ? new SimulatorOperationResult(true, "Removed")
                : new SimulatorOperationResult(false, ExtractError(response.Body) ?? $"HTTP {response.StatusCode}");
        }
        catch (Exception ex) when (IsDaemonOfflineException(ex))
        {
            return new SimulatorOperationResult(false, ex.Message, DaemonOffline: true);
        }
    }

    public async Task<SimulatorWireLogPage?> GetWireLogAsync(
        string deviceId,
        long sinceSeq = 0,
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);

        try
        {
            await EnsureConnectedAsync(cancellationToken).ConfigureAwait(false);
            var uri = $"/control/instances/{Uri.EscapeDataString(deviceId)}/wire-log?sinceSeq={sinceSeq}&limit={limit}";
            var response = await _transport.GetAsync(uri, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            return JsonSerializer.Deserialize<SimulatorWireLogPage>(response.Body, JsonOptions);
        }
        catch (Exception ex) when (IsDaemonOfflineException(ex))
        {
            return null;
        }
    }

    public async Task<SimulatorOperationResult> ClearWireLogAsync(
        string deviceId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);

        try
        {
            await EnsureConnectedAsync(cancellationToken).ConfigureAwait(false);
            var response = await _transport.SendAsync(
                "DELETE",
                $"/control/instances/{Uri.EscapeDataString(deviceId)}/wire-log",
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (response.StatusCode == 404)
            {
                return new SimulatorOperationResult(false, "Instance not found.", NotFound: true);
            }

            return response.IsSuccessStatusCode
                ? new SimulatorOperationResult(true, "Wire log cleared.")
                : new SimulatorOperationResult(false, ExtractError(response.Body) ?? $"HTTP {response.StatusCode}");
        }
        catch (Exception ex) when (IsDaemonOfflineException(ex))
        {
            return new SimulatorOperationResult(false, ex.Message, DaemonOffline: true);
        }
    }

    public async Task<string?> GetStateJsonAsync(
        string deviceId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);

        try
        {
            await EnsureConnectedAsync(cancellationToken).ConfigureAwait(false);
            var response = await _transport.GetAsync(
                $"/control/instances/{Uri.EscapeDataString(deviceId)}/state",
                cancellationToken: cancellationToken).ConfigureAwait(false);

            return response.IsSuccessStatusCode ? response.Body : null;
        }
        catch (Exception ex) when (IsDaemonOfflineException(ex))
        {
            return null;
        }
    }

    public async Task<SimulatorOperationResult> ExecuteActionAsync(
        string deviceId,
        string actionJson,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        ArgumentNullException.ThrowIfNull(actionJson);

        try
        {
            await EnsureConnectedAsync(cancellationToken).ConfigureAwait(false);
            var response = await _transport.PostAsync(
                $"/control/instances/{Uri.EscapeDataString(deviceId)}/action",
                actionJson,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (response.StatusCode == 404)
            {
                return new SimulatorOperationResult(false, ExtractError(response.Body) ?? "Instance not found.", NotFound: true);
            }

            return response.IsSuccessStatusCode
                ? new SimulatorOperationResult(true, "Action executed.", response.Body)
                : new SimulatorOperationResult(false, ExtractError(response.Body) ?? $"HTTP {response.StatusCode}");
        }
        catch (Exception ex) when (IsDaemonOfflineException(ex))
        {
            return new SimulatorOperationResult(false, ex.Message, DaemonOffline: true);
        }
    }

    public async Task<SimulatorOperationResult> ApplyFaultAsync(
        SimulatorFaultRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        try
        {
            await EnsureConnectedAsync(cancellationToken).ConfigureAwait(false);
            var payload = JsonSerializer.Serialize(request, JsonOptions);
            var response = await _transport.PostAsync(
                "/control/faults",
                payload,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (response.StatusCode == 404)
            {
                return new SimulatorOperationResult(false, ExtractError(response.Body) ?? "Instance not found.", NotFound: true);
            }

            return response.IsSuccessStatusCode
                ? new SimulatorOperationResult(true, "Fault applied.", response.Body)
                : new SimulatorOperationResult(false, ExtractError(response.Body) ?? $"HTTP {response.StatusCode}");
        }
        catch (Exception ex) when (IsDaemonOfflineException(ex))
        {
            return new SimulatorOperationResult(false, ex.Message, DaemonOffline: true);
        }
    }

    public async ValueTask DisposeAsync()
    {
        _connectLock.Dispose();
        if (_ownsTransport)
        {
            await _transport.DisposeAsync().ConfigureAwait(false);
        }
    }

    private async Task EnsureConnectedAsync(CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _connected))
        {
            return;
        }

        await _connectLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!_connected)
            {
                await _transport.ConnectAsync(cancellationToken).ConfigureAwait(false);
                _connected = true;
            }
        }
        finally
        {
            _connectLock.Release();
        }
    }

    private static IHttpRestTransport CreateTransport(SimulatorDaemonOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var timeout = TimeSpan.FromSeconds(Math.Clamp(options.TimeoutSeconds, 1, 60));
        var transportOptions = new HttpRestTransportOptions(new Uri(options.BaseUrl.TrimEnd('/')))
        {
            ConnectTimeout = timeout,
            ReadTimeout = timeout,
            WriteTimeout = timeout
        };
        return new HttpRestTransport(transportOptions);
    }

    private static bool IsDaemonOfflineException(Exception ex) =>
        ex is HttpRequestException or TimeoutException or SocketException;

    private static string? ExtractError(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty("error", out var err) &&
                err.ValueKind == JsonValueKind.String)
            {
                return err.GetString();
            }
        }
        catch (JsonException)
        {
            // Ignore non-JSON body.
        }

        return null;
    }
}
