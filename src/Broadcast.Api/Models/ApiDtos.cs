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
    string? SettingsJson = null,
    string? BlueprintId = null,
    DeviceOperationMode Mode = DeviceOperationMode.Real,
    string? SimulatedHost = null,
    int? SimulatedPort = null,
    string? SimulatorSettingsJson = null);

public sealed record SwitchDeviceModeRequest(
    DeviceOperationMode Mode);

public sealed record SwitchPlantModeRequest(
    DeviceOperationMode TargetMode,
    IReadOnlyList<string>? DeviceIds = null,
    bool DryRun = false);

public sealed record PlantModeChangeItemDto(
    string DeviceId,
    string Name,
    string DriverType,
    DeviceOperationMode PreviousMode,
    DeviceOperationMode NextMode,
    string? TargetEndpoint,
    bool Applied,
    string? SkippedReason = null);

public sealed record SwitchPlantModeResultDto(
    bool DryRun,
    DeviceOperationMode TargetMode,
    IReadOnlyList<PlantModeChangeItemDto> Items);

public sealed record DriverMetadataDto(
    string DriverType,
    string Category,
    bool SupportsProtocolSimulation,
    bool IsLegacyFake);

public sealed record SnmpProfileSummaryDto(
    string FileName,
    string ProfileId,
    string Name,
    string DeviceType,
    string Version,
    int PollIntervalSeconds);

public sealed record SaveTopologyRequest(
    IReadOnlyList<TopologyNodePosition>? Nodes,
    IReadOnlyList<TopologyEdge>? Edges,
    string? Name = null,
    string? Description = null,
    string? ParentTopologyId = null,
    TopologyViewLevel ViewLevel = TopologyViewLevel.Detail);

public sealed record TopologyUpdatedNotification(
    string TopologyId,
    string Name,
    bool Deleted,
    DateTimeOffset UpdatedAt);

public sealed record TopologyLiveStateDto(
    IReadOnlyDictionary<string, IReadOnlyList<RouterPort>> PortsByDevice,
    IReadOnlyDictionary<string, IReadOnlyList<Crosspoint>> CrosspointsByDevice,
    IReadOnlyDictionary<string, IReadOnlyList<UmdUpdate>> TalliesByDevice,
    IReadOnlyDictionary<string, IReadOnlyList<Parameter>> ParametersByDevice,
    IReadOnlyDictionary<string, RouterConfigurationSnapshot>? RouterConfigsByDevice = null,
    IReadOnlyDictionary<string, IReadOnlyList<ResolvedPortLabel>>? ResolvedPortLabelsByDevice = null,
    IReadOnlyDictionary<string, IReadOnlyList<SignalEssence>>? SignalEssencesByDevice = null);

public sealed record ValidateTopologyLinkRequest(
    string? SourceBlueprintId,
    int? SourcePortIndex,
    PortMediaType? SourceMediaType,
    string? TargetBlueprintId,
    int? TargetPortIndex,
    PortMediaType? TargetMediaType);

public sealed record SelectSwitcherSourceRequest(
    int SourceIndex);

public sealed record SetSignalStateRequest(
    int PortIndex,
    SignalPresence Presence,
    bool SyncLocked = true);

public sealed record SetOutputLockRequest(
    string Level = "Video",
    bool ForceUnlock = false);

public sealed record SetPortLabelRequest(
    RouterPortDirection Direction,
    int Index,
    string Label,
    string Level = "Video");

public sealed record UpsertPortLabelConfigRequest(
    RouterPortDirection Direction,
    int PortIndex,
    string? FixedLabel,
    PortLabelMode Mode = PortLabelMode.Fixed,
    string Level = "Video",
    bool SyncToHardware = false);

public sealed record SetTakeModeRequest(
    bool Enabled,
    int? OutputIndex = null);

public sealed record SetSerialDirectionRequest(
    int PortIndex,
    SerialPortDirection Direction);

public sealed record UpsertSalvoRequest(
    string? Id,
    string Name,
    IReadOnlyList<SalvoEntry> Entries,
    string? Description = null);

public sealed record UpsertAutomationRuleRequest(
    string? Id,
    string Name,
    bool Enabled,
    string SourceDeviceId,
    AutomationTriggerKind TriggerKind,
    string? AlarmCode,
    string? ParameterId,
    AutomationComparisonOperator? ComparisonOperator,
    double? ThresholdValue,
    int? PortIndex,
    int HoldOffSeconds,
    int CooldownSeconds,
    IReadOnlyList<AutomationActionSpec> Actions);

public sealed record TestAutomationRuleRequest(
    bool DryRun = true);

public sealed record CaptureRouterSnapshotRequest(
    string Name,
    string? Description = null);

public sealed record RestoreRouterSnapshotRequest(
    RouterRestoreScope Scope = RouterRestoreScope.All,
    bool ForceUnlock = false);

public sealed record RecorderPlayRequest(
    int Speed = 100);

public sealed record RecorderRecordRequest(
    string? ClipName = null);

public sealed record RecorderSlotRequest(
    int SlotId);

public sealed record RecorderClipRequest(
    int ClipId);

public sealed record NotificationChannelDto(
    string Id,
    string Name,
    NotificationChannelKind Kind,
    string MaskedTarget,
    int? Port,
    AlarmSeverity MinSeverity,
    bool SuppressDownstream,
    int CooldownSeconds,
    bool Enabled,
    DateTimeOffset UpdatedAt);

public sealed record UpsertNotificationChannelRequest(
    string? Id,
    string Name,
    NotificationChannelKind Kind,
    string? TargetUrlOrHost,
    int? Port = null,
    AlarmSeverity MinSeverity = AlarmSeverity.Warning,
    bool SuppressDownstream = true,
    int CooldownSeconds = 30,
    bool Enabled = true);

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

public sealed record SaveWorkspacePresetRequest(
    string? Id,
    string Name,
    string? Description = null);

public sealed record ImportWorkspaceRequest(
    PlantConfigurationBundle Bundle,
    string? SaveAsName = null,
    string? Description = null,
    bool ApplyNow = true);

public sealed record SetIntercomKeyRequest(bool Pressed);

public sealed record MibFilePayload(
    string FileName,
    string Content);

public sealed record ParseMibsRequest(
    IReadOnlyList<MibFilePayload> Files);
