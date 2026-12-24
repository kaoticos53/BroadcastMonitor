using System.Collections.Concurrent;
using System.Text.Json;
using Broadcast.Contracts;
using Broadcast.Core;
using Broadcast.Drivers.EmberPlus;
using Broadcast.Drivers.HyperDeck;
using Broadcast.Drivers.Nmos;
using Broadcast.Drivers.Prtp;
using Broadcast.Drivers.Simulation;
using Broadcast.Drivers.Snmp;
using Broadcast.Drivers.Swp08;
using Broadcast.Drivers.TslUmd;
using Broadcast.Drivers.Videohub;
using Broadcast.Infrastructure.Catalog;
using Broadcast.Infrastructure.Profiles;
using Broadcast.Protocols.EmberPlus;
using Broadcast.Protocols.HyperDeck;
using Broadcast.Protocols.Nmos;
using Broadcast.Protocols.Prtp;
using Broadcast.Protocols.Swp08;
using Broadcast.Protocols.TslUmd;
using Broadcast.Protocols.Videohub;
using Broadcast.Transports;

namespace Broadcast.Infrastructure.Runtime;

public sealed record DriverFactoryOptions(string ProfilesDirectory);

public sealed record DriverRegistration(
    string DriverType,
    Func<DeviceConfiguration, IDeviceDriver> Factory);

public sealed class DriverFactory : IDriverFactory
{
    private readonly IEventBus _eventBus;
    private readonly IPollingScheduler _pollingScheduler;
    private readonly SnmpProfileLoader _profileLoader;
    private readonly DriverFactoryOptions _options;
    private readonly DeviceCatalogOptions? _catalogOptions;
    private readonly TimeProvider _timeProvider;
    private readonly ConcurrentDictionary<string, Func<DeviceConfiguration, IDeviceDriver>> _registrations =
        new(StringComparer.OrdinalIgnoreCase);

    public DriverFactory(
        IEventBus eventBus,
        IPollingScheduler pollingScheduler,
        SnmpProfileLoader profileLoader,
        DriverFactoryOptions options,
        TimeProvider? timeProvider = null,
        IEnumerable<DriverRegistration>? additionalRegistrations = null,
        DeviceCatalogOptions? catalogOptions = null)
    {
        ArgumentNullException.ThrowIfNull(eventBus);
        ArgumentNullException.ThrowIfNull(pollingScheduler);
        ArgumentNullException.ThrowIfNull(profileLoader);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.ProfilesDirectory);

        _eventBus = eventBus;
        _pollingScheduler = pollingScheduler;
        _profileLoader = profileLoader;
        _options = options;
        _catalogOptions = catalogOptions;
        _timeProvider = timeProvider ?? TimeProvider.System;

        Register("Videohub", CreateVideohubDriver);
        Register("HyperDeck", CreateHyperDeckDriver);
        Register("EmberPlus", CreateEmberPlusDriver);
        Register("Swp08", CreateSwp08Driver);
        Register("Nmos", CreateNmosDriver);
        Register("TslUmd", CreateTslUmdDriver);
        Register("Prtp", CreatePrtpDriver);
        Register("SnmpGeneric", CreateSnmpGenericDriver);
        Register("SimulatedRouter", CreateSimulatedRouterDriver);
        Register("SimulatedTelemetry", CreateSimulatedTelemetryDriver);
        Register("SimulatedSwitcher", CreateSimulatedSwitcherDriver);
        Register("SimulatedSignalSource", CreateSimulatedSignalSourceDriver);

        if (additionalRegistrations is not null)
        {
            foreach (var registration in additionalRegistrations)
            {
                Register(registration.DriverType, registration.Factory);
            }
        }
    }

    public IReadOnlyCollection<string> SupportedDriverTypes =>
        _registrations.Keys
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    public void Register(string driverType, Func<DeviceConfiguration, IDeviceDriver> factory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(driverType);
        ArgumentNullException.ThrowIfNull(factory);
        _registrations[driverType.Trim()] = factory;
    }

    public IDeviceDriver Create(DeviceConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentException.ThrowIfNullOrWhiteSpace(configuration.Id);
        ArgumentException.ThrowIfNullOrWhiteSpace(configuration.Name);
        ArgumentException.ThrowIfNullOrWhiteSpace(configuration.DriverType);

        var effectiveConfig = configuration;
        if (configuration.Mode == DeviceOperationMode.Simulated &&
            SimulatedEndpointAllocator.SupportsProtocolSimulation(configuration.DriverType))
        {
            var simHost = string.IsNullOrWhiteSpace(configuration.SimulatedHost)
                ? "127.0.10.1"
                : configuration.SimulatedHost.Trim();
            var simPort = configuration.SimulatedPort is > 0
                ? configuration.SimulatedPort.Value
                : SimulatedEndpointAllocator.GetDefaultSimulatedPort(configuration.DriverType);
            effectiveConfig = configuration with { Host = simHost, Port = simPort };
        }
        else
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(configuration.Host);
        }

        if (!_registrations.TryGetValue(effectiveConfig.DriverType.Trim(), out var creator))
        {
            throw new NotSupportedException(
                $"Unsupported driver type '{effectiveConfig.DriverType}'. Supported types: {string.Join(", ", SupportedDriverTypes)}.");
        }

        return creator(effectiveConfig);
    }

    private IDeviceDriver CreateVideohubDriver(DeviceConfiguration config)
    {
        var port = config.Port > 0 ? config.Port : VideohubConstants.DefaultPort;
        var metadata = ParseStringDictionary(config.SettingsJson);
        var device = new Device(
            Id: config.Id,
            Name: config.Name,
            DeviceType: "VideoRouter",
            Protocol: "Videohub",
            Endpoint: $"{config.Host}:{port}",
            ConnectionState: ConnectionState.Disconnected,
            ProfileName: null,
            Metadata: metadata);

        var transport = new TcpTransport(new TcpTransportOptions(config.Host, port), _timeProvider);
        return new VideohubDriver(device, transport, _eventBus, timeProvider: _timeProvider);
    }

    private IDeviceDriver CreateHyperDeckDriver(DeviceConfiguration config)
    {
        var port = config.Port > 0 ? config.Port : HyperDeckConstants.DefaultPort;
        var metadata = ParseStringDictionary(config.SettingsJson);
        var device = new Device(
            Id: config.Id,
            Name: config.Name,
            DeviceType: "MediaRecorder",
            Protocol: "HyperDeck",
            Endpoint: $"{config.Host}:{port}",
            ConnectionState: ConnectionState.Disconnected,
            ProfileName: null,
            Metadata: metadata);

        var transport = new TcpTransport(new TcpTransportOptions(config.Host, port), _timeProvider);
        return new HyperDeckDriver(device, transport, _eventBus, timeProvider: _timeProvider);
    }

    private IDeviceDriver CreateEmberPlusDriver(DeviceConfiguration config)
    {
        var port = config.Port > 0 ? config.Port : S101Constants.DefaultPort;
        var metadata = ParseStringDictionary(config.SettingsJson);
        var device = new Device(
            Id: config.Id,
            Name: config.Name,
            DeviceType: "EmberPlusDevice",
            Protocol: "EmberPlus",
            Endpoint: $"{config.Host}:{port}",
            ConnectionState: ConnectionState.Disconnected,
            ProfileName: null,
            Metadata: metadata);

        var transport = new TcpTransport(new TcpTransportOptions(config.Host, port), _timeProvider);
        return new EmberPlusDriver(device, transport, _eventBus, timeProvider: _timeProvider);
    }

    private IDeviceDriver CreateSwp08Driver(DeviceConfiguration config)
    {
        var port = config.Port > 0 ? config.Port : Swp08Constants.DefaultPort;
        var settings = ParseStringDictionary(config.SettingsJson);
        var matrix = ParseByteSetting(settings, "matrix", 0, 15, defaultValue: 0);
        var level = ParseByteSetting(settings, "level", 0, 15, defaultValue: 0);
        var inputCount = ParseIntSetting(settings, "inputCount", 1, 1024, defaultValue: 16);
        var outputCount = ParseIntSetting(settings, "outputCount", 1, 1024, defaultValue: 16);

        var device = new Device(
            Id: config.Id,
            Name: config.Name,
            DeviceType: "VideoRouter",
            Protocol: "Swp08",
            Endpoint: $"{config.Host}:{port}",
            ConnectionState: ConnectionState.Disconnected,
            ProfileName: null,
            Metadata: settings);

        var transport = new TcpTransport(new TcpTransportOptions(config.Host, port), _timeProvider);
        return new Swp08Driver(
            device,
            transport,
            _eventBus,
            timeProvider: _timeProvider,
            matrix: matrix,
            defaultLevel: level,
            inputCount: inputCount,
            outputCount: outputCount);
    }

    private IDeviceDriver CreateNmosDriver(DeviceConfiguration config)
    {
        var port = config.Port > 0 ? config.Port : NmosConstants.DefaultPort;
        var settings = ParseStringDictionary(config.SettingsJson);

        var scheme = GetOptionalSetting(settings, "scheme") ?? "http";
        var queryApiVersion = GetOptionalSetting(settings, "apiVersion")
            ?? GetOptionalSetting(settings, "queryApiVersion")
            ?? NmosConstants.DefaultQueryApiVersion;
        var connectionApiVersion = GetOptionalSetting(settings, "connectionApiVersion")
            ?? NmosConstants.DefaultConnectionApiVersion;
        var pollIntervalSeconds = ParseIntSetting(settings, "pollIntervalSeconds", 1, 3600, defaultValue: 5);
        var timeoutSeconds = ParseIntSetting(settings, "timeoutSeconds", 1, 120, defaultValue: 5);

        Dictionary<string, string>? defaultHeaders = null;
        var authorization = GetOptionalSetting(settings, "authorization");
        if (!string.IsNullOrWhiteSpace(authorization))
        {
            defaultHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Authorization"] = authorization
            };
        }

        var transportOptions = HttpRestTransportOptions.FromHostPort(
            config.Host,
            port,
            scheme,
            defaultHeaders) with
        {
            ConnectTimeout = TimeSpan.FromSeconds(timeoutSeconds),
            ReadTimeout = TimeSpan.FromSeconds(timeoutSeconds),
            WriteTimeout = TimeSpan.FromSeconds(timeoutSeconds)
        };

        var device = new Device(
            Id: config.Id,
            Name: config.Name,
            DeviceType: "VideoRouter",
            Protocol: "Nmos",
            Endpoint: transportOptions.BaseUri.ToString().TrimEnd('/'),
            ConnectionState: ConnectionState.Disconnected,
            ProfileName: null,
            Metadata: settings);

        var transport = new HttpRestTransport(transportOptions, timeProvider: _timeProvider);
        var enableWebSocketRaw = GetOptionalSetting(settings, "enableWebSocket");
        var enableWebSocket = !string.Equals(enableWebSocketRaw, "false", StringComparison.OrdinalIgnoreCase) &&
                              !string.Equals(enableWebSocketRaw, "0", StringComparison.OrdinalIgnoreCase);

        return new NmosRouterDriver(
            device,
            transport,
            _eventBus,
            pollingScheduler: _pollingScheduler,
            timeProvider: _timeProvider,
            queryApiVersion: queryApiVersion,
            connectionApiVersion: connectionApiVersion,
            pollInterval: TimeSpan.FromSeconds(pollIntervalSeconds),
            webSocketClientFactory: new WebSocketClientFactory(TimeSpan.FromSeconds(timeoutSeconds)),
            enableWebSocketSubscriptions: enableWebSocket);
    }

    private IDeviceDriver CreateTslUmdDriver(DeviceConfiguration config)
    {
        var port = config.Port > 0 ? config.Port : TslUmdConstants.DefaultPort;
        var settings = ParseStringDictionary(config.SettingsJson);

        var versionRaw = settings is not null && settings.TryGetValue("version", out var v) ? v?.Trim() : null;
        var version = string.Equals(versionRaw, "3.1", StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(versionRaw, "v31", StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(versionRaw, "v3.1", StringComparison.OrdinalIgnoreCase)
            ? TslUmdVersion.V31
            : TslUmdVersion.V50;

        var transportKind = settings is not null && settings.TryGetValue("transport", out var t) ? t?.Trim() : "udp";
        var useTcp = string.Equals(transportKind, "tcp", StringComparison.OrdinalIgnoreCase);

        var dleStxRaw = settings is not null && settings.TryGetValue("dleStx", out var d) ? d?.Trim() : "default";
        var useDleStx = version == TslUmdVersion.V50 && dleStxRaw?.ToLowerInvariant() switch
        {
            "true" or "on" or "1" => true,
            "false" or "off" or "0" => false,
            _ => useTcp
        };

        var brightness = ParseByteSetting(settings, "brightness", 0, TslUmdConstants.MaxBrightness, TslUmdConstants.MaxBrightness);
        var localPort = ParseIntSetting(settings, "localPort", 0, 65535, defaultValue: 0);

        var device = new Device(
            Id: config.Id,
            Name: config.Name,
            DeviceType: "TallyDisplay",
            Protocol: "TslUmd",
            Endpoint: $"{config.Host}:{port}",
            ConnectionState: ConnectionState.Disconnected,
            ProfileName: null,
            Metadata: settings);

        ITransport transport = useTcp
            ? new TcpTransport(new TcpTransportOptions(config.Host, port), _timeProvider)
            : new UdpTransport(new UdpTransportOptions(config.Host, port, localPort), _timeProvider);

        return new TslUmdDriver(
            device,
            transport,
            _eventBus,
            version: version,
            useDleStx: useDleStx,
            defaultBrightness: brightness,
            timeProvider: _timeProvider);
    }

    private IDeviceDriver CreatePrtpDriver(DeviceConfiguration config)
    {
        var port = config.Port > 0 ? config.Port : PrtpCodec.DefaultPort;
        var settings = ParseStringDictionary(config.SettingsJson);
        var keyCount = ParseIntSetting(settings, "keyCount", 4, 64, defaultValue: 24);
        var localPort = ParseIntSetting(settings, "localPort", 0, 65535, defaultValue: 0);

        var device = new Device(
            Id: config.Id,
            Name: config.Name,
            DeviceType: "IntercomPanel",
            Protocol: "Prtp",
            Endpoint: $"{config.Host}:{port}",
            ConnectionState: ConnectionState.Disconnected,
            ProfileName: null,
            Metadata: settings);

        var transport = new UdpTransport(new UdpTransportOptions(config.Host, port, localPort), _timeProvider);
        return new PrtpIntercomDriver(
            device,
            transport,
            _eventBus,
            defaultKeyCount: keyCount,
            timeProvider: _timeProvider);
    }

    private IDeviceDriver CreateSnmpGenericDriver(DeviceConfiguration config)
    {
        var profileFullPath = ResolveProfilePath(config.ProfilePath);
        var profile = _profileLoader.LoadFromFile(profileFullPath);
        var settings = ParseStringDictionary(config.SettingsJson);

        var port = config.Port > 0 ? config.Port : profile.DefaultPort;
        var community = settings is not null && settings.TryGetValue("community", out var comm) && !string.IsNullOrWhiteSpace(comm)
            ? comm
            : "public";

        var snmpVersion = string.Equals(profile.EffectiveVersion, "v1", StringComparison.OrdinalIgnoreCase)
            ? SnmpProtocolVersion.V1
            : SnmpProtocolVersion.V2c;

        var device = new Device(
            Id: config.Id,
            Name: config.Name,
            DeviceType: profile.DeviceType,
            Protocol: "SNMP",
            Endpoint: $"{config.Host}:{port}",
            ConnectionState: ConnectionState.Disconnected,
            ProfileName: profile.ProfileId,
            Metadata: settings);

        var transport = new SnmpTransport(
            new SnmpTransportOptions(config.Host, port, community, snmpVersion),
            _timeProvider);

        return new SnmpGenericDriver(
            device,
            transport,
            profile,
            _eventBus,
            _pollingScheduler,
            _timeProvider);
    }

    public IDeviceDriver? CreateAuxiliarySnmpDriver(DeviceConfiguration config)
    {
        ArgumentNullException.ThrowIfNull(config);

        if (string.Equals(config.DriverType, "SnmpGeneric", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(config.ProfilePath))
        {
            return null;
        }

        var effectiveHost = config.Mode == DeviceOperationMode.Simulated &&
                            !string.IsNullOrWhiteSpace(config.SimulatedHost)
            ? config.SimulatedHost
            : config.Host;

        if (string.IsNullOrWhiteSpace(effectiveHost))
        {
            return null;
        }

        var profileFullPath = ResolveProfilePath(config.ProfilePath);
        var profile = _profileLoader.LoadFromFile(profileFullPath);
        var settings = ParseStringDictionary(config.SettingsJson);

        var defaultSnmpPort = profile.DefaultPort > 0 ? profile.DefaultPort : 161;
        var snmpPort = ParseIntSetting(settings, "snmpPort", 1, 65535, defaultValue: defaultSnmpPort);
        var community = GetOptionalSetting(settings, "snmpCommunity")
            ?? GetOptionalSetting(settings, "community")
            ?? "public";

        var snmpVersion = string.Equals(profile.EffectiveVersion, "v1", StringComparison.OrdinalIgnoreCase)
            ? SnmpProtocolVersion.V1
            : SnmpProtocolVersion.V2c;

        var device = new Device(
            Id: config.Id,
            Name: config.Name,
            DeviceType: profile.DeviceType,
            Protocol: "SNMP",
            Endpoint: $"{effectiveHost}:{snmpPort}",
            ConnectionState: ConnectionState.Disconnected,
            ProfileName: profile.ProfileId,
            Metadata: settings);

        var transport = new SnmpTransport(
            new SnmpTransportOptions(effectiveHost, snmpPort, community, snmpVersion),
            _timeProvider);

        return new SnmpGenericDriver(
            device,
            transport,
            profile,
            _eventBus,
            _pollingScheduler,
            _timeProvider);
    }

    private IDeviceDriver CreateSimulatedRouterDriver(DeviceConfiguration config)
    {
        var metadata = ParseStringDictionary(config.SettingsJson);
        var blueprint = TryLoadBlueprint(config.BlueprintId);

        if (blueprint is not null &&
            string.Equals(blueprint.DriverType, "Videohub", StringComparison.OrdinalIgnoreCase))
        {
            var vhOptions = BuildSimulatedVideohubOptions(blueprint, config.Name);
            var vhDevice = new Device(
                Id: config.Id,
                Name: config.Name,
                DeviceType: "VideoRouter",
                Protocol: "SimulatedVideohub",
                Endpoint: $"{config.Host}:{config.Port}",
                ConnectionState: ConnectionState.Disconnected,
                ProfileName: blueprint.Id,
                Metadata: metadata);

            return new SimulatedVideohubDriver(vhDevice, _eventBus, vhOptions, _timeProvider);
        }

        SimulatedRouterOptions? routerOptions = null;
        if (blueprint?.Ports is { Count: > 0 } bpPorts)
        {
            var inLabels = bpPorts
                .Where(p => p.Direction == RouterPortDirection.Input && IsVideoOrSignalMedia(p.MediaType))
                .OrderBy(p => p.Index)
                .Select(p => p.Label)
                .ToArray();
            var outLabels = bpPorts
                .Where(p => p.Direction == RouterPortDirection.Output && IsVideoOrSignalMedia(p.MediaType))
                .OrderBy(p => p.Index)
                .Select(p => p.Label)
                .ToArray();

            if (inLabels.Length > 0 && outLabels.Length > 0)
            {
                routerOptions = new SimulatedRouterOptions(inLabels, outLabels);
            }
        }
        else if (metadata is not null && (metadata.ContainsKey("inputCount") || metadata.ContainsKey("outputCount")))
        {
            var inCount = ParseIntSetting(metadata, "inputCount", 1, 256, 8);
            var outCount = ParseIntSetting(metadata, "outputCount", 1, 256, 8);
            routerOptions = new SimulatedRouterOptions(
                Enumerable.Range(1, inCount).Select(i => $"Input {i}").ToArray(),
                Enumerable.Range(1, outCount).Select(i => $"Output {i}").ToArray());
        }

        var device = new Device(
            Id: config.Id,
            Name: config.Name,
            DeviceType: "VideoRouter",
            Protocol: "Simulated",
            Endpoint: $"{config.Host}:{config.Port}",
            ConnectionState: ConnectionState.Disconnected,
            ProfileName: blueprint?.Id,
            Metadata: metadata);

        return new SimulatedRouterDriver(device, _eventBus, _timeProvider, routerOptions);
    }

    private static SimulatedVideohubOptions BuildSimulatedVideohubOptions(DeviceBlueprint blueprint, string fallbackName)
    {
        var ports = blueprint.Ports ?? [];
        var videoInputs = ports
            .Where(p => p.Direction == RouterPortDirection.Input && IsVideoOrSignalMedia(p.MediaType))
            .OrderBy(p => p.Index)
            .ToArray();
        var monitoringOutputs = ports
            .Where(p => p.Direction == RouterPortDirection.Output && IsMonitoringPort(p))
            .OrderBy(p => p.Index)
            .ToArray();
        var videoOutputs = ports
            .Where(p => p.Direction == RouterPortDirection.Output && IsVideoOrSignalMedia(p.MediaType) && !IsMonitoringPort(p))
            .OrderBy(p => p.Index)
            .ToArray();
        var serialPorts = ports
            .Where(p => p.Direction == RouterPortDirection.Output && p.MediaType == PortMediaType.Rs422)
            .OrderBy(p => p.Index)
            .ToArray();

        var inputStatuses = new Dictionary<int, PortHardwareStatus>();
        for (var i = 0; i < videoInputs.Length; i++)
        {
            inputStatuses[i] = videoInputs[i].MediaType == PortMediaType.OpticalSdi
                ? PortHardwareStatus.Optical
                : PortHardwareStatus.Bnc;
        }

        var outputStatuses = new Dictionary<int, PortHardwareStatus>();
        for (var i = 0; i < videoOutputs.Length; i++)
        {
            outputStatuses[i] = videoOutputs[i].MediaType == PortMediaType.OpticalSdi
                ? PortHardwareStatus.Optical
                : PortHardwareStatus.Bnc;
        }

        var serialDirs = new Dictionary<int, SerialPortDirection>();
        for (var i = 0; i < serialPorts.Length; i++)
        {
            serialDirs[i] = SerialPortDirection.Auto;
        }

        return new SimulatedVideohubOptions
        {
            ModelName = string.IsNullOrWhiteSpace(blueprint.Name) ? fallbackName : blueprint.Name,
            ProtocolVersion = "2.8",
            InputLabels = videoInputs.Select(p => p.Label).ToArray(),
            OutputLabels = videoOutputs.Select(p => p.Label).ToArray(),
            MonitoringOutputLabels = monitoringOutputs.Select(p => p.Label).ToArray(),
            SerialPortLabels = serialPorts.Select(p => p.Label).ToArray(),
            VideoInputStatuses = inputStatuses,
            VideoOutputStatuses = outputStatuses,
            SerialPortDirections = serialDirs
        };
    }

    private static bool IsVideoOrSignalMedia(PortMediaType media) =>
        media is PortMediaType.Sdi3G or PortMediaType.Sdi6G or PortMediaType.Sdi12G or PortMediaType.OpticalSdi or PortMediaType.FiberSt2110;

    private static bool IsMonitoringPort(PortBlueprint port) =>
        port.Label.StartsWith("MON ", StringComparison.OrdinalIgnoreCase) ||
        (port.ProtocolName?.Contains("Monitoring", StringComparison.OrdinalIgnoreCase) ?? false);

    private DeviceBlueprint? TryLoadBlueprint(string? blueprintId)
    {
        if (string.IsNullOrWhiteSpace(blueprintId) ||
            _catalogOptions is null ||
            string.IsNullOrWhiteSpace(_catalogOptions.CatalogDirectory) ||
            !Directory.Exists(_catalogOptions.CatalogDirectory))
        {
            return null;
        }

        var trimmed = blueprintId.Trim();
        if (trimmed.Length > 64 || !trimmed.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
        {
            return null;
        }

        var root = Path.GetFullPath(_catalogOptions.CatalogDirectory);
        var normalizedRoot = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        var candidate = Path.GetFullPath(Path.Combine(normalizedRoot, $"{trimmed}.json"));
        if (!candidate.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase) || !File.Exists(candidate))
        {
            return null;
        }

        var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            PropertyNameCaseInsensitive = true,
            Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
        };

        var json = File.ReadAllText(candidate);
        return JsonSerializer.Deserialize<DeviceBlueprint>(json, jsonOptions);
    }

    private IDeviceDriver CreateSimulatedTelemetryDriver(DeviceConfiguration config)
    {
        var metadata = ParseStringDictionary(config.SettingsJson);
        var device = new Device(
            Id: config.Id,
            Name: config.Name,
            DeviceType: "BroadcastServer",
            Protocol: "Simulated",
            Endpoint: $"{config.Host}:{config.Port}",
            ConnectionState: ConnectionState.Disconnected,
            ProfileName: null,
            Metadata: metadata);

        return new SimulatedTelemetryDriver(device, _eventBus, _pollingScheduler, _timeProvider);
    }

    private IDeviceDriver CreateSimulatedSwitcherDriver(DeviceConfiguration config)
    {
        var metadata = ParseStringDictionary(config.SettingsJson);
        var device = new Device(
            Id: config.Id,
            Name: config.Name,
            DeviceType: "VisionMixer",
            Protocol: "Simulated",
            Endpoint: $"{config.Host}:{config.Port}",
            ConnectionState: ConnectionState.Disconnected,
            ProfileName: null,
            Metadata: metadata);

        return new SimulatedSwitcherDriver(device, _eventBus, _timeProvider);
    }

    private IDeviceDriver CreateSimulatedSignalSourceDriver(DeviceConfiguration config)
    {
        var metadata = ParseStringDictionary(config.SettingsJson);
        var device = new Device(
            Id: config.Id,
            Name: config.Name,
            DeviceType: "SignalSource",
            Protocol: "Simulated",
            Endpoint: $"{config.Host}:{config.Port}",
            ConnectionState: ConnectionState.Disconnected,
            ProfileName: null,
            Metadata: metadata);

        return new SimulatedSignalSourceDriver(device, _eventBus, _timeProvider);
    }

    private string ResolveProfilePath(string? profilePath)
    {
        if (string.IsNullOrWhiteSpace(profilePath))
        {
            throw new ArgumentException("SnmpGeneric driver requires a non-empty ProfilePath.", nameof(profilePath));
        }

        if (Path.IsPathRooted(profilePath))
        {
            throw new ArgumentException("ProfilePath must be a relative path inside the profiles directory.", nameof(profilePath));
        }

        var baseDir = Path.GetFullPath(_options.ProfilesDirectory);
        var normalizedBase = baseDir.EndsWith(Path.DirectorySeparatorChar)
            ? baseDir
            : baseDir + Path.DirectorySeparatorChar;

        var candidate = Path.GetFullPath(Path.Combine(baseDir, profilePath));
        if (!candidate.StartsWith(normalizedBase, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"ProfilePath '{profilePath}' escapes the profiles directory.", nameof(profilePath));
        }

        if (!string.Equals(Path.GetExtension(candidate), ".json", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"ProfilePath '{profilePath}' must reference a .json file.", nameof(profilePath));
        }

        if (!File.Exists(candidate))
        {
            throw new FileNotFoundException($"SNMP profile file not found: '{profilePath}'.", candidate);
        }

        return candidate;
    }

    private static string? GetOptionalSetting(IReadOnlyDictionary<string, string>? settings, string key) =>
        settings is not null && settings.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value.Trim()
            : null;

    private static byte ParseByteSetting(
        IReadOnlyDictionary<string, string>? settings,
        string key,
        byte min,
        byte max,
        byte defaultValue)
    {
        var value = ParseIntSetting(settings, key, min, max, defaultValue);
        return (byte)value;
    }

    private static int ParseIntSetting(
        IReadOnlyDictionary<string, string>? settings,
        string key,
        int min,
        int max,
        int defaultValue)
    {
        if (settings is null || !settings.TryGetValue(key, out var raw) || string.IsNullOrWhiteSpace(raw))
        {
            return defaultValue;
        }

        if (!int.TryParse(raw, out var parsed) || parsed < min || parsed > max)
        {
            throw new FormatException($"Setting '{key}' value '{raw}' must be an integer between {min} and {max}.");
        }

        return parsed;
    }

    private static IReadOnlyDictionary<string, string>? ParseStringDictionary(string? settingsJson)
    {
        if (string.IsNullOrWhiteSpace(settingsJson))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(settingsJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                result[prop.Name] = prop.Value.ValueKind == JsonValueKind.String
                    ? prop.Value.GetString() ?? string.Empty
                    : prop.Value.GetRawText();
            }

            return result;
        }
        catch (JsonException ex)
        {
            throw new FormatException($"SettingsJson is not valid JSON: {ex.Message}", ex);
        }
    }
}
