namespace Broadcast.Core;

public sealed record SimulatorDaemonInstanceDto(
    string Id,
    string Protocol,
    string BindAddress,
    int Port,
    bool IsListening,
    int ConnectedClientCount,
    int ExtraLatencyMs,
    bool ForceNak,
    bool TimeoutNoAck,
    int PacketLossPercent,
    string Summary);

public sealed record SimulatorDaemonStatus(
    bool Available,
    IReadOnlyList<SimulatorDaemonInstanceDto> Instances,
    string? Error = null);

public sealed record SimulatorWireLogEntryDto(
    long Seq,
    DateTimeOffset Timestamp,
    string Direction,
    string Remote,
    string Summary,
    string? RawPreview = null,
    double? LatencyMs = null);

public sealed record SimulatorWireLogPage(
    string InstanceId,
    long LatestSeq,
    IReadOnlyList<SimulatorWireLogEntryDto> Entries);

public sealed record SimulatorProvisionRequest(
    string Id,
    string Protocol,
    string BindAddress,
    int Port,
    string? OptionsJson = null);

public sealed record SimulatorProvisionResult(
    bool Ok,
    SimulatorDaemonInstanceDto? Instance = null,
    string? Error = null,
    bool DaemonOffline = false);

public sealed record SimulatorFaultRequest(
    string DeviceId,
    string FaultType,
    int? LatencyMs = null,
    int? InputIndex = null,
    bool? Enabled = null,
    int? Percent = null);

public sealed record SimulatorOperationResult(
    bool Ok,
    string? Message = null,
    string? DataJson = null,
    bool DaemonOffline = false,
    bool NotFound = false);
