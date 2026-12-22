using Broadcast.Core;
using Broadcast.Protocols.TslUmd;
using Broadcast.Protocols.Videohub;

namespace Broadcast.Simulators.Profiles;

public enum SimulatorProtocol
{
    Videohub,
    Swp08,
    TslUmd,
    Nmos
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
    FaultInjectionOptions? Faults = null);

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
