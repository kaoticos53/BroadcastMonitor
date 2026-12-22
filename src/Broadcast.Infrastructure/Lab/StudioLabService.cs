using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Broadcast.Contracts;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;
using Broadcast.Transports;

namespace Broadcast.Infrastructure.Lab;

public sealed class StudioLabService : IStudioLabService
{
    private static readonly Regex SlugRegex = new("^[a-zA-Z0-9_-]{1,64}$", RegexOptions.Compiled);

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly StudioLabOptions _options;
    private readonly IDeviceRegistry _deviceRegistry;
    private readonly ITopologyRepository _topologyRepository;
    private readonly ISalvoRepository _salvoRepository;
    private readonly IDeviceManager? _deviceManager;
    private readonly IHttpRestTransport? _controlTransport;
    private readonly TimeProvider _timeProvider;

    public StudioLabService(
        StudioLabOptions options,
        IDeviceRegistry deviceRegistry,
        ITopologyRepository topologyRepository,
        ISalvoRepository salvoRepository,
        IDeviceManager? deviceManager = null,
        IHttpRestTransport? controlTransport = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(deviceRegistry);
        ArgumentNullException.ThrowIfNull(topologyRepository);
        ArgumentNullException.ThrowIfNull(salvoRepository);

        _options = options;
        _deviceRegistry = deviceRegistry;
        _topologyRepository = topologyRepository;
        _salvoRepository = salvoRepository;
        _deviceManager = deviceManager;
        _controlTransport = controlTransport;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<IReadOnlyList<StudioLabScenario>> ListScenariosAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_options.ScenariosDirectory) || !Directory.Exists(_options.ScenariosDirectory))
        {
            return [];
        }

        var root = GetNormalizedRootPath();
        var list = new List<StudioLabScenario>();

        foreach (var filePath in Directory.EnumerateFiles(root, "*.json", SearchOption.TopDirectoryOnly)
                     .OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            await using var stream = File.OpenRead(filePath);
            var scenario = await JsonSerializer.DeserializeAsync<StudioLabScenario>(stream, JsonOptions, cancellationToken)
                .ConfigureAwait(false);
            if (scenario is not null && !string.IsNullOrWhiteSpace(scenario.Id) && SlugRegex.IsMatch(scenario.Id))
            {
                list.Add(scenario);
            }
        }

        return list.OrderBy(s => s.Mode, StringComparer.OrdinalIgnoreCase)
            .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public async Task<LabApplyResult?> ApplyScenarioAsync(string scenarioId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(scenarioId) || !SlugRegex.IsMatch(scenarioId))
        {
            return null;
        }

        var scenarios = await ListScenariosAsync(cancellationToken).ConfigureAwait(false);
        var scenario = scenarios.FirstOrDefault(s => string.Equals(s.Id, scenarioId, StringComparison.OrdinalIgnoreCase));
        if (scenario is null)
        {
            return null;
        }

        var now = _timeProvider.GetUtcNow();
        var warnings = new List<string>();
        var devicesApplied = 0;

        if (_deviceManager is not null)
        {
            foreach (var deviceConfig in scenario.Devices)
            {
                try
                {
                    await _deviceManager.UpsertAndApplyAsync(deviceConfig, cancellationToken).ConfigureAwait(false);
                    devicesApplied++;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    warnings.Add($"Device '{deviceConfig.Id}': {ex.Message}");
                }
            }
        }

        var layout = new TopologyLayout(
            Nodes: scenario.TopologyNodes,
            Edges: scenario.TopologyEdges,
            UpdatedAt: now,
            Id: scenario.TopologyId,
            Name: scenario.TopologyName,
            Description: scenario.Description);

        await _topologyRepository.SaveAsync(scenario.TopologyId, layout, cancellationToken).ConfigureAwait(false);

        var salvosApplied = 0;
        foreach (var salvoSpec in scenario.Salvos)
        {
            var salvo = new RoutingSalvo(
                Id: salvoSpec.Id,
                Name: salvoSpec.Name,
                Entries: salvoSpec.Entries,
                Description: salvoSpec.Description,
                UpdatedAt: now);
            await _salvoRepository.UpsertAsync(salvo, cancellationToken).ConfigureAwait(false);
            salvosApplied++;
        }

        return new LabApplyResult(
            ScenarioId: scenario.Id,
            TopologyId: scenario.TopologyId,
            DevicesApplied: devicesApplied,
            NodesApplied: scenario.TopologyNodes.Count,
            EdgesApplied: scenario.TopologyEdges.Count,
            SalvosApplied: salvosApplied,
            Warnings: warnings,
            AppliedAt: now);
    }

    public async Task<LabFaultResult> InjectFaultAsync(LabFaultRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.DeviceId) || string.IsNullOrWhiteSpace(request.FaultType))
        {
            return new LabFaultResult(
                request.DeviceId ?? string.Empty,
                request.FaultType ?? string.Empty,
                "invalid",
                Succeeded: false,
                "DeviceId and FaultType are required.");
        }

        var deviceId = request.DeviceId.Trim();
        var faultType = request.FaultType.Trim().ToLowerInvariant();

        // Handle in-process virtual signal source faults directly.
        var driver = _deviceRegistry.GetDriver(deviceId);
        if (driver is ISignalSourceProvider signalSource &&
            faultType is "signal_los" or "signal_bars" or "signal_black" or "signal_present" or "sync_lost")
        {
            var (presence, syncLocked) = faultType switch
            {
                "signal_los" => (SignalPresence.LossOfSignal, false),
                "signal_bars" => (SignalPresence.Bars, true),
                "signal_black" => (SignalPresence.Black, true),
                "sync_lost" => (SignalPresence.Present, false),
                _ => (SignalPresence.Present, true)
            };

            var updated = await signalSource.SetSimulatedSignalStateAsync(
                    request.InputIndex ?? 0,
                    presence,
                    syncLocked,
                    cancellationToken)
                .ConfigureAwait(false);

            return new LabFaultResult(
                deviceId,
                faultType,
                "in-process",
                Succeeded: true,
                $"Set '{updated.SignalName}' port {updated.SourcePortIndex} -> {updated.Presence} (sync={updated.SyncLocked}).");
        }

        // Forward external simulator faults via IHttpRestTransport.
        var payload = JsonSerializer.Serialize(new
        {
            deviceId,
            faultType,
            latencyMs = request.LatencyMs,
            inputIndex = request.InputIndex
        }, JsonOptions);

        var ownsTransport = _controlTransport is null;
        IHttpRestTransport transport = _controlTransport ?? CreateDefaultControlTransport();
        try
        {
            var response = await transport.PostAsync("/control/faults", payload, "application/json", null, cancellationToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                return new LabFaultResult(
                    deviceId,
                    faultType,
                    "external",
                    Succeeded: false,
                    $"Simulator returned HTTP {response.StatusCode}: {response.Body}");
            }

            return new LabFaultResult(
                deviceId,
                faultType,
                "external",
                Succeeded: true,
                $"Fault '{faultType}' sent to external simulator for '{deviceId}'.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new LabFaultResult(
                deviceId,
                faultType,
                "external",
                Succeeded: false,
                $"External simulator control API unreachable at {_options.SimulatorControlBaseUrl}: {ex.Message}");
        }
        finally
        {
            if (ownsTransport)
            {
                await transport.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private IHttpRestTransport CreateDefaultControlTransport()
    {
        var baseUri = new Uri(
            string.IsNullOrWhiteSpace(_options.SimulatorControlBaseUrl)
                ? "http://127.0.0.1:8099"
                : _options.SimulatorControlBaseUrl);

        return new HttpRestTransport(
            new HttpRestTransportOptions(baseUri)
            {
                ConnectTimeout = TimeSpan.FromSeconds(3),
                ReadTimeout = TimeSpan.FromSeconds(3),
                WriteTimeout = TimeSpan.FromSeconds(3)
            },
            timeProvider: _timeProvider);
    }

    private string GetNormalizedRootPath()
    {
        var full = Path.GetFullPath(_options.ScenariosDirectory);
        return full.EndsWith(Path.DirectorySeparatorChar) ? full : full + Path.DirectorySeparatorChar;
    }
}
