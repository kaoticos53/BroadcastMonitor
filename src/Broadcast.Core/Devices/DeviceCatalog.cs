namespace Broadcast.Core;

public enum PortMediaType
{
    Generic = 0,
    Sdi3G = 1,
    Sdi12G = 2,
    FiberSt2110 = 3,
    AesAudio = 4,
    Madi = 5,
    Dante = 6,
    TslUmd = 7,
    Gpi = 8,
    Genlock = 9,
    Ptp = 10,
    EthernetControl = 11,
    Rs232 = 12,
    Rs422 = 13,
    AcPower = 14,
    Sdi6G = 15,
    OpticalSdi = 16,
    UsbVideo = 17
}

public enum DeviceRole
{
    Ingest = 0,
    Production = 1,
    Mcr = 2,
    Playout = 3,
    Distribution = 4,
    Infrastructure = 5
}

public enum ControlTransportKind
{
    Tcp = 0,
    Udp = 1,
    Serial = 2,
    HttpRest = 3,
    WebSocket = 4,
    Snmp = 5,
    Virtual = 6
}

public sealed record PortBlueprint(
    int Index,
    string Label,
    RouterPortDirection Direction,
    PortMediaType MediaType,
    string? ProtocolName = null,
    string? Description = null,
    IReadOnlyList<PortMediaType>? AcceptedMediaTypes = null,
    IReadOnlyList<string>? AllowedProtocols = null);

public sealed record OperationDescriptor(
    string Name,
    string Description,
    string? Capability = null);

public sealed record BlueprintSimulatorDefaults(
    bool SupportsSimulation,
    int DefaultSimulatedPort,
    string? DefaultSimulatorSettingsJson = null);

public sealed record DeviceBlueprint(
    string Id,
    string Name,
    DeviceRole Role,
    string DriverType,
    ControlTransportKind ControlTransport,
    int DefaultPort,
    string ControlProtocol,
    string Description,
    string? ConfigurationGuide = null,
    string? SnmpProfilePath = null,
    string? DefaultSettingsJson = null,
    IReadOnlyList<PortBlueprint>? Ports = null,
    IReadOnlyList<OperationDescriptor>? Operations = null,
    BlueprintSimulatorDefaults? SimulatorDefaults = null);

public sealed record PortCompatibilityResult(
    bool IsCompatible,
    string Severity,
    string? WarningMessage = null,
    string? Suggestion = null);

public static class PortCompatibilityValidator
{
    public static IReadOnlyList<PortMediaType> GetAcceptedMediaTypes(PortBlueprint? port)
    {
        if (port is null) return [PortMediaType.Generic];
        if (port.AcceptedMediaTypes is { Count: > 0 }) return port.AcceptedMediaTypes;
        return [port.MediaType];
    }

    public static IReadOnlyList<string> GetAllowedProtocols(PortBlueprint? port)
    {
        if (port is null) return [];
        if (port.AllowedProtocols is { Count: > 0 }) return port.AllowedProtocols;
        if (!string.IsNullOrWhiteSpace(port.ProtocolName)) return [port.ProtocolName.Trim()];
        return [];
    }

    public static PortCompatibilityResult Validate(PortBlueprint? source, PortBlueprint? target)
    {
        var sourceMediaList = GetAcceptedMediaTypes(source);
        var targetMediaList = GetAcceptedMediaTypes(target);

        PortCompatibilityResult? bestResult = null;
        foreach (var sMedia in sourceMediaList)
        {
            foreach (var tMedia in targetMediaList)
            {
                var candidate = ValidateMedia(sMedia, tMedia);
                if (candidate.IsCompatible && candidate.Severity == "Ok")
                {
                    bestResult = candidate;
                    break;
                }
                if (bestResult is null || ScoreSeverity(candidate) > ScoreSeverity(bestResult))
                {
                    bestResult = candidate;
                }
            }
            if (bestResult is { IsCompatible: true, Severity: "Ok" }) break;
        }

        var mediaResult = bestResult ?? new PortCompatibilityResult(IsCompatible: true, Severity: "Ok");
        if (!mediaResult.IsCompatible)
        {
            return mediaResult;
        }

        var sourceProtocols = GetAllowedProtocols(source);
        var targetProtocols = GetAllowedProtocols(target);
        if (sourceProtocols.Count > 0 && targetProtocols.Count > 0 &&
            (IsControlPort(source) || IsControlPort(target)))
        {
            var overlap = sourceProtocols.Any(sp =>
                targetProtocols.Any(tp => string.Equals(sp.Trim(), tp.Trim(), StringComparison.OrdinalIgnoreCase)));
            if (!overlap)
            {
                return new PortCompatibilityResult(
                    IsCompatible: false,
                    Severity: "Error",
                    WarningMessage: $"Control protocol mismatch ({string.Join("/", sourceProtocols)} → {string.Join("/", targetProtocols)}).",
                    Suggestion: "Use a compatible control protocol supported by both device templates.");
            }
        }

        return mediaResult;
    }

    private static int ScoreSeverity(PortCompatibilityResult r) => r.Severity switch
    {
        "Ok" => 4,
        "Info" => 3,
        "Warning" => 2,
        _ => 1
    };

    private static bool IsControlPort(PortBlueprint? port)
    {
        if (port is null) return false;
        return GetAcceptedMediaTypes(port).Any(m =>
            m is PortMediaType.EthernetControl or PortMediaType.Rs232 or PortMediaType.Rs422 or PortMediaType.TslUmd or PortMediaType.Gpi or PortMediaType.Ptp);
    }

    public static PortCompatibilityResult ValidateMedia(PortMediaType sourceMedia, PortMediaType targetMedia)
    {
        if (sourceMedia == PortMediaType.Generic ||
            targetMedia == PortMediaType.Generic ||
            sourceMedia == targetMedia)
        {
            return new PortCompatibilityResult(IsCompatible: true, Severity: "Ok");
        }

        if (IsSdi(sourceMedia) && IsSdi(targetMedia))
        {
            return new PortCompatibilityResult(
                IsCompatible: true,
                Severity: "Info",
                WarningMessage: $"SDI bandwidth mismatch ({FormatMedia(sourceMedia)} → {FormatMedia(targetMedia)}).",
                Suggestion: "Verify both endpoints support format auto-negotiation or down/up-conversion.");
        }

        if ((IsSdi(sourceMedia) && targetMedia == PortMediaType.OpticalSdi) ||
            (sourceMedia == PortMediaType.OpticalSdi && IsSdi(targetMedia)))
        {
            return new PortCompatibilityResult(
                IsCompatible: false,
                Severity: "Warning",
                WarningMessage: "Optical SDI and electrical coaxial SDI require optical-to-electrical conversion.",
                Suggestion: "Insert an Optical-to-SDI transceiver/converter.");
        }

        if ((IsSdi(sourceMedia) && targetMedia == PortMediaType.FiberSt2110) ||
            (sourceMedia == PortMediaType.FiberSt2110 && IsSdi(targetMedia)))
        {
            return new PortCompatibilityResult(
                IsCompatible: false,
                Severity: "Warning",
                WarningMessage: $"Direct {FormatMedia(sourceMedia)} ↔ {FormatMedia(targetMedia)} link requires conversion.",
                Suggestion: "Insert an SDI-to-IP Gateway (NMOS ST 2110) between these ports.");
        }

        if (IsAudio(sourceMedia) && IsAudio(targetMedia))
        {
            return new PortCompatibilityResult(
                IsCompatible: false,
                Severity: "Warning",
                WarningMessage: $"Audio format mismatch ({FormatMedia(sourceMedia)} → {FormatMedia(targetMedia)}).",
                Suggestion: "Use an audio embedder/converter between these ports.");
        }

        if ((sourceMedia == PortMediaType.Genlock && targetMedia == PortMediaType.Ptp) ||
            (sourceMedia == PortMediaType.Ptp && targetMedia == PortMediaType.Genlock))
        {
            return new PortCompatibilityResult(
                IsCompatible: false,
                Severity: "Warning",
                WarningMessage: "Analog Genlock and IEEE 1588 PTP require a sync bridge.",
                Suggestion: "Route through an SPG/PTP master clock generator.");
        }

        if ((sourceMedia == PortMediaType.Rs232 && targetMedia == PortMediaType.Rs422) ||
            (sourceMedia == PortMediaType.Rs422 && targetMedia == PortMediaType.Rs232))
        {
            return new PortCompatibilityResult(
                IsCompatible: false,
                Severity: "Warning",
                WarningMessage: "Serial electrical standard mismatch (RS-232 vs RS-422).",
                Suggestion: "Use an RS-232/RS-422 converter.");
        }

        if (sourceMedia == PortMediaType.AcPower || targetMedia == PortMediaType.AcPower)
        {
            return new PortCompatibilityResult(
                IsCompatible: false,
                Severity: "Error",
                WarningMessage: "Cannot connect AC Power to a signal or control port.",
                Suggestion: "Connect AC Power outputs only to device power inputs.");
        }

        return new PortCompatibilityResult(
            IsCompatible: false,
            Severity: "Error",
            WarningMessage: $"Incompatible port media: {FormatMedia(sourceMedia)} → {FormatMedia(targetMedia)}.",
            Suggestion: "Check port protocols or use an appropriate interface converter.");
    }

    private static bool IsSdi(PortMediaType media) =>
        media is PortMediaType.Sdi3G or PortMediaType.Sdi6G or PortMediaType.Sdi12G;

    private static bool IsAudio(PortMediaType media) =>
        media is PortMediaType.AesAudio or PortMediaType.Madi or PortMediaType.Dante;

    private static string FormatMedia(PortMediaType media) => media switch
    {
        PortMediaType.Sdi3G => "3G-SDI",
        PortMediaType.Sdi6G => "6G-SDI",
        PortMediaType.Sdi12G => "12G-SDI",
        PortMediaType.OpticalSdi => "Optical SDI",
        PortMediaType.UsbVideo => "USB-C Video",
        PortMediaType.FiberSt2110 => "ST 2110 Fiber",
        PortMediaType.AesAudio => "AES Audio",
        PortMediaType.Madi => "MADI",
        PortMediaType.Dante => "Dante",
        PortMediaType.TslUmd => "TSL UMD",
        PortMediaType.Gpi => "GPI/GPO",
        PortMediaType.Genlock => "Genlock",
        PortMediaType.Ptp => "PTP IEEE 1588",
        PortMediaType.EthernetControl => "Ethernet Control",
        PortMediaType.Rs232 => "RS-232",
        PortMediaType.Rs422 => "RS-422",
        PortMediaType.AcPower => "AC Power",
        _ => "Generic"
    };
}
