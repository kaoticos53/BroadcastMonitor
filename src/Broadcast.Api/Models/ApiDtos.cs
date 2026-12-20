using Broadcast.Core;

namespace Broadcast.Api.Models;

public sealed record DeviceSummaryDto(
    string Id,
    string Name,
    string DeviceType,
    string Protocol,
    string Endpoint,
    ConnectionState ConnectionState,
    string? ProfileName,
    IReadOnlyDictionary<string, string>? Metadata,
    IReadOnlyList<string> Capabilities);

public sealed record UpsertDeviceRequest(
    string Id,
    string Name,
    string DeviceType,
    string Protocol,
    string Endpoint,
    string? ProfileName = null,
    IReadOnlyDictionary<string, string>? Metadata = null);

public sealed record RouteCrosspointRequest(
    int DestinationIndex,
    int SourceIndex,
    string Level = "Video");

public sealed record SendUmdRequest(
    int Index,
    string Text,
    TallyState LeftTally = TallyState.Off,
    TallyState RightTally = TallyState.Off,
    TallyState TextTally = TallyState.Off,
    int Screen = 0);

public sealed record ExecuteCommandRequest(
    string Action,
    IReadOnlyDictionary<string, object?>? Arguments = null);

public sealed record AcknowledgeAlarmRequest(
    string? AcknowledgedBy = null);

public sealed record DeviceConfigurationRequest(
    string? Id,
    string Name,
    string DriverType,
    string Host,
    int Port,
    bool Enabled = true,
    string? ProfilePath = null,
    string? SettingsJson = null);

public sealed record SnmpProfileSummaryDto(
    string FileName,
    string ProfileId,
    string Name,
    string DeviceType,
    string Version,
    int PollIntervalSeconds);

public sealed record SaveTopologyRequest(
    IReadOnlyList<TopologyNodePosition>? Nodes,
    IReadOnlyList<TopologyEdge>? Edges);

public sealed record SetOutputLockRequest(
    string Level = "Video",
    bool ForceUnlock = false);

public sealed record UpsertSalvoRequest(
    string? Id,
    string Name,
    IReadOnlyList<SalvoEntry> Entries,
    string? Description = null);

public sealed record LoginRequest(
    string Username,
    string Password);

public sealed record LoginResponse(
    string Token,
    string Username,
    string Role,
    DateTimeOffset ExpiresAt);

public sealed record AuthStatusDto(
    bool AuthEnabled,
    bool Authenticated,
    string? Username,
    string? Role);
