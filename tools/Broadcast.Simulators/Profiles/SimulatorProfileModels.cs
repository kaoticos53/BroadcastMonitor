using Broadcast.Core;
using Broadcast.Protocols.TslUmd;
using Broadcast.Protocols.Videohub;

namespace Broadcast.Simulators.Profiles;

public enum SimulatorProtocol
{
    Videohub,
    Swp08,
    TslUmd,
    Nmos,
    HyperDeck,
    Snmp,
    EmberPlus,
    Prtp
}

public sealed record SimulatorProfile(
    string Id,
    string Name,
    SimulatorProtocol Protocol,
    int Port = 0,
    VideohubProfileOptions? Videohub = null,
    Swp08ProfileOptions? Swp08 = null,
    TslUmdProfileOptions? TslUmd = null,
    NmosProfileOptions? Nmos = null,
    FaultInjectionOptions? Faults = null,
    HyperDeckProfileOptions? HyperDeck = null,
    SnmpProfileOptions? Snmp = null,
    EmberPlusProfileOptions? EmberPlus = null,
    PrtpProfileOptions? Prtp = null);

public sealed record VideohubProfileOptions
{
    public string ModelName { get; init; } = "Blackmagic Smart Videohub";
    public int VideoInputs { get; init; } = 8;
    public int VideoOutputs { get; init; } = 8;
    public int MonitoringOutputs { get; init; }
    public int SerialPorts { get; init; }
    public IReadOnlyDictionary<int, string>? InputLabels { get; init; }
    public IReadOnlyDictionary<int, string>? OutputLabels { get; init; }
    public IReadOnlyList<int>? LockedOutputs { get; init; }
    public IReadOnlyDictionary<int, string>? InputStatuses { get; init; }
    public IReadOnlyDictionary<int, string>? OutputStatuses { get; init; }
    public bool TakeMode { get; init; }
    public IReadOnlyDictionary<int, SerialPortDirection>? SerialPortDirections { get; init; }
}

public sealed record Swp08ProfileOptions
{
    public int InputCount { get; init; } = 16;
    public int OutputCount { get; init; } = 16;
    public IReadOnlyList<byte>? Matrices { get; init; }
    public IReadOnlyList<byte>? Levels { get; init; }
    public IReadOnlyList<int>? ProtectedDestinations { get; init; }
}

public sealed record TslUmdDisplayEntry(
    int Screen,
    int Index,
    string Text,
    TallyState LeftTally = TallyState.Off,
    TallyState RightTally = TallyState.Off,
    TallyState TextTally = TallyState.Off);

public sealed record TslUmdProfileOptions
{
    public string Version { get; init; } = "5.0";
    public string Transport { get; init; } = "udp";
    public bool DleStx { get; init; }
    public byte Brightness { get; init; } = TslUmdConstants.MaxBrightness;
    public int AutoCycleMs { get; init; }
    public IReadOnlyList<TslUmdDisplayEntry>? InitialDisplays { get; init; }

    public TslUmdVersion ParsedVersion =>
        string.Equals(Version?.Trim(), "3.1", StringComparison.OrdinalIgnoreCase)
            ? TslUmdVersion.V31
            : TslUmdVersion.V50;

    public bool UseTcp =>
        string.Equals(Transport?.Trim(), "tcp", StringComparison.OrdinalIgnoreCase);
}

public sealed record NmosProfileOptions
{
    public string NodeLabel { get; init; } = "Simulated NMOS Node";
    public string DeviceLabel { get; init; } = "Simulated ST 2110 Device";
    public string QueryApiVersion { get; init; } = "v1.3";
    public string ConnectionApiVersion { get; init; } = "v1.1";
    public int SenderCount { get; init; } = 8;
    public int ReceiverCount { get; init; } = 8;
    public IReadOnlyDictionary<int, string>? SenderLabels { get; init; }
    public IReadOnlyDictionary<int, string>? ReceiverLabels { get; init; }
    public IReadOnlyDictionary<int, string>? ReceiverFormats { get; init; }
    public IReadOnlyDictionary<int, int>? InitialRoutes { get; init; }
}

public sealed record HyperDeckClipSeed(
    int ClipId,
    string Name,
    string StartTimecode,
    string Duration);

public sealed record HyperDeckProfileOptions
{
    public string ModelName { get; init; } = "HyperDeck Studio HD Pro";
    public string ProtocolVersion { get; init; } = "1.12";
    public string VideoFormat { get; init; } = "1080p50";
    public string Slot1Status { get; init; } = "mounted";
    public string Slot1Volume { get; init; } = "SSD_A";
    public int Slot1RemainingSeconds { get; init; } = 7200;
    public string Slot2Status { get; init; } = "mounted";
    public string Slot2Volume { get; init; } = "SSD_B";
    public int Slot2RemainingSeconds { get; init; } = 10800;
    public IReadOnlyList<HyperDeckClipSeed>? InitialClips { get; init; }
}

public sealed record SnmpProfileOptions
{
    public string ProfilePath { get; init; } = "generic-mib2.json";
    public string? ProfilesDirectory { get; init; }
    public string Community { get; init; } = "public";
    public string TrapTargetHost { get; init; } = "127.0.0.1";
    public int TrapTargetPort { get; init; } = 162;
    public int WalkRowCount { get; init; } = 4;
    public IReadOnlyDictionary<string, string>? InitialValues { get; init; }
}

public sealed record EmberPlusParameterSeed(
    int[] Path,
    string Identifier,
    string? Description = null,
    object? Value = null,
    string? Unit = null);

public sealed record EmberPlusProfileOptions
{
    public string RootIdentifier { get; init; } = "Root";
    public string RootDescription { get; init; } = "Simulated Ember+ Device";
    public IReadOnlyList<EmberPlusParameterSeed>? Parameters { get; init; }
}

public sealed record PrtpProfileOptions
{
    public string ModelName { get; init; } = "Kroma/AEQ TP5024";
    public int KeyCount { get; init; } = 24;
    public IReadOnlyDictionary<int, string>? KeyLabels { get; init; }
}
