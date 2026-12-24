export type ConnectionState =
  | 'Disconnected'
  | 'Connecting'
  | 'Connected'
  | 'Reconnecting'
  | 'Faulted';

export type AlarmSeverity = 'Ok' | 'Warning' | 'Critical' | 'Unknown';

export type AlarmState = 'Active' | 'Cleared' | 'Acked';

export type RouterPortDirection = 'Input' | 'Output';

export type TallyState = 'Off' | 'Red' | 'Green' | 'Amber';

export type SignalRStatus =
  | 'disconnected'
  | 'connecting'
  | 'connected'
  | 'reconnecting';

export interface DeviceSummary {
  id: string;
  name: string;
  deviceType: string;
  protocol: string;
  endpoint: string;
  connectionState: ConnectionState;
  profileName?: string | null;
  metadata?: Record<string, string> | null;
  capabilities: string[];
}

export interface UpsertDeviceRequest {
  id: string;
  name: string;
  deviceType: string;
  protocol: string;
  endpoint: string;
  profileName?: string | null;
  metadata?: Record<string, string> | null;
}

export interface Parameter {
  deviceId: string;
  id: string;
  name: string;
  value: unknown;
  timestamp: string;
  unit?: string | null;
  isValid: boolean;
  portIndex?: number | null;
  portDirection?: RouterPortDirection | null;
  category?: string | null;
}

export interface Alarm {
  id: string;
  deviceId: string;
  code: string;
  severity: AlarmSeverity;
  message: string;
  state: AlarmState;
  raisedAt: string;
  ackedAt?: string | null;
  ackedBy?: string | null;
  clearedAt?: string | null;
}

export type RouterLockOwnership = 'Unlocked' | 'Owned' | 'LockedByOther';

export type SerialPortDirection = 'Control' | 'Slave' | 'Auto';

export type PortHardwareStatus = 'Unknown' | 'Bnc' | 'Optical' | 'None';

export interface RouterPort {
  index: number;
  label: string;
  direction: RouterPortDirection;
  level?: string | null;
  isLocked: boolean;
  lockOwnership?: RouterLockOwnership;
}

export interface Crosspoint {
  deviceId: string;
  destinationIndex: number;
  sourceIndex: number;
  level: string;
  isLocked: boolean;
  updatedAt?: string | null;
  lockOwnership?: RouterLockOwnership;
}

export interface RouterConfigurationSnapshot {
  deviceId: string;
  modelName?: string | null;
  friendlyName?: string | null;
  protocolVersion?: string | null;
  takeMode: boolean;
  outputTakeModes: Record<string, boolean>;
  videoInputStatuses: Record<string, PortHardwareStatus>;
  videoOutputStatuses: Record<string, PortHardwareStatus>;
  serialPortDirections: Record<string, SerialPortDirection>;
  videoOutputLocks: Record<string, RouterLockOwnership>;
  monitoringOutputLocks: Record<string, RouterLockOwnership>;
  serialPortLocks: Record<string, RouterLockOwnership>;
  initialDumpCompleted: boolean;
  updatedAt: string;
}

export interface RouterConfigurationChangedEvent {
  deviceId: string;
  configuration: RouterConfigurationSnapshot;
  occurredAt: string;
}

export interface SetPortLabelRequest {
  direction: RouterPortDirection;
  index: number;
  label: string;
  level?: string;
}

export interface SetTakeModeRequest {
  enabled: boolean;
  outputIndex?: number | null;
}

export interface SetSerialDirectionRequest {
  portIndex: number;
  direction: SerialPortDirection;
}

export interface UmdUpdate {
  index: number;
  text: string;
  leftTally: TallyState;
  rightTally: TallyState;
  textTally: TallyState;
  screen: number;
}

export interface SendUmdRequest {
  index: number;
  text: string;
  leftTally: TallyState;
  rightTally: TallyState;
  textTally: TallyState;
  screen: number;
}

export interface CommandResult {
  commandId: string;
  succeeded: boolean;
  message?: string | null;
  completedAt?: string | null;
}

export interface ParameterChangedEvent {
  deviceId: string;
  parameter: Parameter;
  occurredAt: string;
  previousParameter?: Parameter | null;
}

export interface AlarmRaisedEvent {
  deviceId: string;
  alarm: Alarm;
  occurredAt: string;
}

export interface AlarmClearedEvent {
  deviceId: string;
  alarm: Alarm;
  occurredAt: string;
}

export interface CrosspointChangedEvent {
  deviceId: string;
  crosspoint: Crosspoint;
  occurredAt: string;
  previousCrosspoint?: Crosspoint | null;
}

export interface RouterInventoryChangedEvent {
  deviceId: string;
  ports: RouterPort[];
  occurredAt: string;
}

export interface TallyChangedEvent {
  deviceId: string;
  update: UmdUpdate;
  occurredAt: string;
  previousUpdate?: UmdUpdate | null;
}

export interface ConnectionStateChangedEvent {
  deviceId: string;
  previousState: ConnectionState;
  currentState: ConnectionState;
  occurredAt: string;
  reason?: string | null;
}

export type DeviceOperationMode = 'Real' | 'Simulated';

export interface DeviceConfiguration {
  id: string;
  name: string;
  driverType: string;
  host: string;
  port: number;
  enabled: boolean;
  profilePath?: string | null;
  settingsJson?: string | null;
  blueprintId?: string | null;
  mode?: DeviceOperationMode;
  simulatedHost?: string | null;
  simulatedPort?: number | null;
  simulatorSettingsJson?: string | null;
}

export type PortMediaType =
  | 'Generic'
  | 'Sdi3G'
  | 'Sdi12G'
  | 'FiberSt2110'
  | 'AesAudio'
  | 'Madi'
  | 'Dante'
  | 'TslUmd'
  | 'Gpi'
  | 'Genlock'
  | 'Ptp'
  | 'EthernetControl'
  | 'Rs232'
  | 'Rs422'
  | 'AcPower'
  | 'Sdi6G'
  | 'OpticalSdi'
  | 'UsbVideo';

export type DeviceRole =
  | 'Ingest'
  | 'Production'
  | 'Mcr'
  | 'Playout'
  | 'Distribution'
  | 'Infrastructure';

export type ControlTransportKind =
  | 'Tcp'
  | 'Udp'
  | 'Serial'
  | 'HttpRest'
  | 'WebSocket'
  | 'Snmp'
  | 'Virtual';

export interface PortBlueprint {
  index: number;
  label: string;
  direction: RouterPortDirection;
  mediaType: PortMediaType;
  protocolName?: string | null;
  description?: string | null;
  acceptedMediaTypes?: PortMediaType[] | null;
  allowedProtocols?: string[] | null;
}

export interface OperationDescriptor {
  name: string;
  description: string;
  capability?: string | null;
}

export interface BlueprintSimulatorDefaults {
  supportsSimulation: boolean;
  defaultSimulatedPort: number;
  defaultSimulatorSettingsJson?: string | null;
}

export interface DeviceBlueprint {
  id: string;
  name: string;
  role: DeviceRole;
  driverType: string;
  controlTransport: ControlTransportKind;
  defaultPort: number;
  controlProtocol: string;
  description: string;
  configurationGuide?: string | null;
  snmpProfilePath?: string | null;
  defaultSettingsJson?: string | null;
  ports?: PortBlueprint[] | null;
  operations?: OperationDescriptor[] | null;
  simulatorDefaults?: BlueprintSimulatorDefaults | null;
}

export interface PortCompatibilityResult {
  isCompatible: boolean;
  severity: 'Ok' | 'Info' | 'Warning' | 'Error';
  warningMessage?: string | null;
  suggestion?: string | null;
}

export interface ValidateTopologyLinkRequest {
  sourceBlueprintId?: string | null;
  sourcePortIndex?: number | null;
  sourceMediaType?: PortMediaType | null;
  targetBlueprintId?: string | null;
  targetPortIndex?: number | null;
  targetMediaType?: PortMediaType | null;
}

export type SwitcherBus = 'Program' | 'Preview';

export type SwitcherTransitionType = 'Cut' | 'Auto';

export interface SwitcherSource {
  index: number;
  label: string;
}

export interface SwitcherState {
  deviceId: string;
  programSourceIndex: number;
  previewSourceIndex: number;
  sources: SwitcherSource[];
  lastTransition: SwitcherTransitionType;
  updatedAt?: string | null;
}

export interface SwitcherStateChangedEvent {
  deviceId: string;
  state: SwitcherState;
  occurredAt: string;
  previousState?: SwitcherState | null;
}

export type SignalPresence =
  | 'Present'
  | 'Bars'
  | 'Black'
  | 'LossOfSignal'
  | 'Degraded';

export interface SignalEssence {
  sourceDeviceId: string;
  sourcePortIndex: number;
  signalName: string;
  videoFormat: string;
  mediaLabel: string;
  presence: SignalPresence;
  audioChannels: number;
  audioLevelDbfs?: number | null;
  syncLocked: boolean;
  tallyState: TallyState;
  updatedAt: string;
}

export interface SignalEssenceChangedEvent {
  deviceId: string;
  essence: SignalEssence;
  occurredAt: string;
  previousEssence?: SignalEssence | null;
}

export interface SignalTraceHopDto {
  deviceId: string;
  inputPortIndex?: number | null;
  outputPortIndex?: number | null;
  edgeId?: string | null;
  signalType: SignalType;
  level?: string | null;
}

export interface SignalProbeResult {
  topologyId: string;
  nodeId: string;
  portIndex?: number | null;
  direction: string;
  essence?: SignalEssence | null;
  pathHops: SignalTraceHopDto[];
  isImpacted: boolean;
  impactReason?: string | null;
}

export interface SetSignalStateRequest {
  portIndex: number;
  presence: SignalPresence;
  syncLocked?: boolean;
}

export interface LabSalvoSpec {
  id: string;
  name: string;
  entries: SalvoEntry[];
  description?: string | null;
}

export interface StudioLabScenario {
  id: string;
  name: string;
  description: string;
  mode: string;
  topologyId: string;
  topologyName: string;
  devices: DeviceConfiguration[];
  topologyNodes: TopologyNodePosition[];
  topologyEdges: TopologyEdge[];
  salvos: LabSalvoSpec[];
  simulatorCommandHint?: string | null;
}

export interface LabApplyResult {
  scenarioId: string;
  topologyId: string;
  devicesApplied: number;
  nodesApplied: number;
  edgesApplied: number;
  salvosApplied: number;
  warnings: string[];
  appliedAt: string;
}

export interface LabFaultRequest {
  deviceId: string;
  faultType: string;
  latencyMs?: number | null;
  inputIndex?: number | null;
}

export interface LabFaultResult {
  deviceId: string;
  faultType: string;
  target: string;
  succeeded: boolean;
  message: string;
}

export interface SnmpProfileSummary {
  fileName: string;
  profileId: string;
  name: string;
  deviceType: string;
  version: string;
  pollIntervalSeconds: number;
}

export interface TelemetrySample {
  deviceId: string;
  parameterId: string;
  numericValue: number;
  timestamp: string;
}

export interface AlarmHistoryEntry {
  id: number;
  alarmId: string;
  deviceId: string;
  severity: AlarmSeverity;
  state: AlarmState;
  message: string;
  raisedAt: string;
  ackedAt?: string | null;
  clearedAt?: string | null;
}

export type TimeRangeKey = '15m' | '1h' | '24h';

export type SignalType =
  | 'Generic'
  | 'Sdi'
  | 'St2110'
  | 'Audio'
  | 'Tally'
  | 'Control'
  | 'Power'
  | 'Reference'
  | 'AudioAnalog'
  | 'AudioAes'
  | 'AudioDante'
  | 'Hdmi'
  | 'Ethernet'
  | 'Rf';

export type TopologyNodeKind =
  | 'Device'
  | 'VirtualSource'
  | 'VirtualDestination'
  | 'Group'
  | 'Subsystem'
  | 'OffPageConnector';

export type TopologyViewLevel = 'Detail' | 'Macro';

export interface BoundaryPortRef {
  id: string;
  label: string;
  direction: RouterPortDirection;
  signalType?: SignalType;
  portGroup?: string | null;
  wireLabel?: string | null;
  offPageNodeId?: string | null;
  targetLabel?: string | null;
}

export interface TopologyBreadcrumbItem {
  id: string;
  name: string;
  viewLevel: TopologyViewLevel;
}

export interface BoundaryMismatch {
  subsystemNodeId: string;
  childTopologyId?: string | null;
  boundaryPortId: string;
  reason: string;
}

export interface TopologyHierarchyReport {
  topologyId: string;
  breadcrumbs: TopologyBreadcrumbItem[];
  children: TopologySummary[];
  boundaryMismatches: BoundaryMismatch[];
}

export interface TopologyNodePosition {
  deviceId: string;
  x: number;
  y: number;
  kind?: TopologyNodeKind;
  label?: string | null;
  subtitle?: string | null;
  groupId?: string | null;
  childTopologyId?: string | null;
  rackLocation?: string | null;
  patchPanelRef?: string | null;
  brand?: string | null;
  model?: string | null;
  width?: number | null;
  height?: number | null;
  boundaryPorts?: BoundaryPortRef[] | null;
  offPageDirection?: RouterPortDirection | null;
  offPageTargetLabel?: string | null;
  linkedBoundaryPortId?: string | null;
  linkedTopologyId?: string | null;
  signalType?: SignalType | null;
}

export interface TopologyEdge {
  id: string;
  sourceDeviceId: string;
  targetDeviceId: string;
  label?: string | null;
  signalType?: SignalType;
  sourcePortIndex?: number | null;
  targetPortIndex?: number | null;
  level?: string | null;
  wireLabel?: string | null;
  busGroupId?: string | null;
  portGroup?: string | null;
  aggregatedCount?: number | null;
  aggregatedSummary?: string | null;
  sourceBoundaryPortId?: string | null;
  targetBoundaryPortId?: string | null;
  protocolName?: string | null;
}

export interface TopologyLayout {
  nodes: TopologyNodePosition[];
  edges: TopologyEdge[];
  updatedAt: string;
  id?: string;
  name?: string;
  description?: string | null;
  parentTopologyId?: string | null;
  viewLevel?: TopologyViewLevel;
}

export interface TopologySummary {
  id: string;
  name: string;
  description?: string | null;
  nodeCount: number;
  edgeCount: number;
  updatedAt: string;
  parentTopologyId?: string | null;
  viewLevel?: TopologyViewLevel;
}

export interface SaveTopologyRequest {
  nodes: TopologyNodePosition[];
  edges: TopologyEdge[];
  name?: string | null;
  description?: string | null;
  parentTopologyId?: string | null;
  viewLevel?: TopologyViewLevel;
}

export interface PlantConfigurationBundle {
  devices: DeviceConfiguration[];
  topologies: TopologyLayout[];
  portLabels: PortLabelConfig[];
  salvos: RoutingSalvo[];
  automationRules: AutomationRule[];
  schemaVersion?: number;
}

export interface PlantPresetSummary {
  id: string;
  name: string;
  description?: string | null;
  deviceCount: number;
  topologyCount: number;
  salvoCount: number;
  ruleCount: number;
  updatedAt: string;
}

export interface PlantPresetApplyResult {
  presetId: string;
  name: string;
  devicesApplied: number;
  topologiesApplied: number;
  portLabelsApplied: number;
  salvosApplied: number;
  rulesApplied: number;
  warnings: string[];
  appliedAt: string;
}

export interface SaveWorkspacePresetRequest {
  id?: string | null;
  name: string;
  description?: string | null;
}

export interface ImportWorkspaceRequest {
  bundle: PlantConfigurationBundle;
  saveAsName?: string | null;
  description?: string | null;
  applyNow?: boolean;
}

export interface TopologyUpdatedEvent {
  topologyId: string;
  name: string;
  deleted: boolean;
  updatedAt: string;
}

export type PortLabelMode = 'Fixed' | 'FollowUpstream';

export interface PortLabelConfig {
  deviceId: string;
  direction: RouterPortDirection;
  level: string;
  portIndex: number;
  fixedLabel?: string | null;
  mode: PortLabelMode;
  updatedAt?: string | null;
}

export interface ResolvedPortLabel {
  deviceId: string;
  direction: RouterPortDirection;
  level: string;
  portIndex: number;
  fixedLabel?: string | null;
  nativeLabel?: string | null;
  tracedSourceLabel?: string | null;
  tracedSourceDeviceId?: string | null;
  tracedSourcePortIndex?: number | null;
  mode: PortLabelMode;
  effectiveLabel: string;
  isLostOrImpacted: boolean;
}

export interface PortLabelChangedEvent {
  deviceId: string;
  config?: PortLabelConfig | null;
  occurredAt: string;
  deletedKey?: string | null;
}

export interface UpsertPortLabelConfigRequest {
  direction: RouterPortDirection;
  portIndex: number;
  fixedLabel?: string | null;
  mode: PortLabelMode;
  level?: string;
  syncToHardware?: boolean;
}

export interface PortTechnicalMetric {
  id: string;
  name: string;
  category: string;
  valueText: string;
  unit?: string | null;
  sourceDeviceId: string;
  isInheritedFromUpstream: boolean;
  timestamp: string;
  isValid: boolean;
}

export interface PortTechnicalSnapshot {
  topologyId: string;
  nodeId: string;
  portIndex: number;
  direction: 'in' | 'out';
  level: string;
  label?: ResolvedPortLabel | null;
  mediaType?: PortMediaType | null;
  hardwareStatus?: PortHardwareStatus | null;
  serialDirection?: SerialPortDirection | null;
  essence?: SignalEssence | null;
  metrics: PortTechnicalMetric[];
  pathHops: SignalTraceHopDto[];
  activeAlarms: Alarm[];
  isImpacted: boolean;
  impactReason?: string | null;
}

export interface TopologyLiveState {
  portsByDevice: Record<string, RouterPort[]>;
  crosspointsByDevice: Record<string, Crosspoint[]>;
  talliesByDevice: Record<string, UmdUpdate[]>;
  parametersByDevice: Record<string, Parameter[]>;
  routerConfigsByDevice?: Record<string, RouterConfigurationSnapshot>;
  resolvedPortLabelsByDevice?: Record<string, ResolvedPortLabel[]>;
  signalEssencesByDevice?: Record<string, SignalEssence[]>;
}

export interface SalvoEntry {
  deviceId: string;
  destinationIndex: number;
  sourceIndex: number;
  level: string;
}

export interface RoutingSalvo {
  id: string;
  name: string;
  entries: SalvoEntry[];
  description?: string | null;
  updatedAt?: string | null;
}

export interface UpsertSalvoRequest {
  id?: string | null;
  name: string;
  entries: SalvoEntry[];
  description?: string | null;
}

export interface SalvoEntryExecutionResult {
  deviceId: string;
  destinationIndex: number;
  sourceIndex: number;
  level: string;
  succeeded: boolean;
  error?: string | null;
}

export interface SalvoExecutionResult {
  salvoId: string;
  salvoName: string;
  allSucceeded: boolean;
  succeededCount: number;
  failedCount: number;
  results: SalvoEntryExecutionResult[];
  executedAt: string;
}

export type UserRole = 'Viewer' | 'Operator' | 'Admin';

export interface AuthStatus {
  authEnabled: boolean;
  authenticated: boolean;
  username?: string | null;
  role?: string | null;
}

export interface LoginResponse {
  token: string;
  username: string;
  role: string;
  expiresAt: string;
}

export interface AuditLogEntry {
  id: number;
  timestamp: string;
  actor: string;
  role: string;
  action: string;
  targetId: string;
  details?: string | null;
  succeeded: boolean;
}

export type AutomationTriggerKind =
  | 'AlarmActive'
  | 'ConnectionLost'
  | 'SignalLos'
  | 'ParameterThreshold';

export type AutomationComparisonOperator = 'Gt' | 'Gte' | 'Lt' | 'Lte' | 'Eq';

export type AutomationActionKind =
  | 'ExecuteSalvo'
  | 'RouteCrosspoint'
  | 'SendTally'
  | 'LockOutput';

export interface AutomationActionSpec {
  kind: AutomationActionKind;
  salvoId?: string | null;
  targetDeviceId?: string | null;
  destinationIndex?: number | null;
  sourceIndex?: number | null;
  level?: string;
  lockState?: boolean | null;
  tallyIndex?: number | null;
  tallyScreen?: number;
  tallyText?: string | null;
  tallyState?: TallyState | null;
}

export interface AutomationRule {
  id: string;
  name: string;
  enabled: boolean;
  sourceDeviceId: string;
  triggerKind: AutomationTriggerKind;
  alarmCode?: string | null;
  parameterId?: string | null;
  comparisonOperator?: AutomationComparisonOperator | null;
  thresholdValue?: number | null;
  portIndex?: number | null;
  holdOffSeconds: number;
  cooldownSeconds: number;
  actions: AutomationActionSpec[];
  updatedAt?: string | null;
}

export interface UpsertAutomationRuleRequest {
  id?: string | null;
  name: string;
  enabled: boolean;
  sourceDeviceId: string;
  triggerKind: AutomationTriggerKind;
  alarmCode?: string | null;
  parameterId?: string | null;
  comparisonOperator?: AutomationComparisonOperator | null;
  thresholdValue?: number | null;
  portIndex?: number | null;
  holdOffSeconds: number;
  cooldownSeconds: number;
  actions: AutomationActionSpec[];
}

export interface AutomationActionResult {
  kind: AutomationActionKind;
  succeeded: boolean;
  message: string;
}

export interface AutomationExecutionRecord {
  id: number;
  ruleId: string;
  ruleName: string;
  sourceDeviceId: string;
  triggerSummary: string;
  dryRun: boolean;
  allSucceeded: boolean;
  actionResults: AutomationActionResult[];
  executedAt: string;
}

export interface AutomationRuleTriggeredEvent {
  deviceId: string;
  execution: AutomationExecutionRecord;
  occurredAt: string;
}

export interface TieLineRouteRequest {
  topologyId: string;
  sourceDeviceId: string;
  sourcePortIndex: number;
  targetDeviceId: string;
  targetPortIndex: number;
  level?: string;
}

export interface TieLineHopCommand {
  deviceId: string;
  sourcePortIndex: number;
  destinationPortIndex: number;
  level: string;
  edgeId?: string | null;
  nextDeviceId?: string | null;
  nextInputPortIndex?: number | null;
}

export interface TieLineRoutePlan {
  succeeded: boolean;
  hops: TieLineHopCommand[];
  totalHops: number;
  error?: string | null;
}

export interface TieLineHopExecutionResult {
  deviceId: string;
  sourcePortIndex: number;
  destinationPortIndex: number;
  level: string;
  succeeded: boolean;
  previousSourcePortIndex?: number | null;
  error?: string | null;
}

export interface TieLineExecutionResult {
  allSucceeded: boolean;
  rolledBack: boolean;
  hopResults: TieLineHopExecutionResult[];
  executedAt: string;
  error?: string | null;
}

export interface RouterSnapshot {
  id: string;
  deviceId: string;
  name: string;
  description?: string | null;
  capturedAt: string;
  ports: RouterPort[];
  crosspoints: Crosspoint[];
  configuration?: RouterConfigurationSnapshot | null;
}

export interface RouterDiffItem {
  category: string;
  key: string;
  expectedValue?: string | null;
  actualValue?: string | null;
  changeKind: string;
}

export interface RouterSnapshotDiff {
  snapshotId: string;
  snapshotName: string;
  deviceId: string;
  hasDrift: boolean;
  items: RouterDiffItem[];
  comparedAt: string;
}

export interface RouterRestoreResult {
  snapshotId: string;
  deviceId: string;
  scope: string;
  succeeded: boolean;
  appliedCount: number;
  failedCount: number;
  messages: string[];
  restoredAt: string;
}

export interface CaptureRouterSnapshotRequest {
  name: string;
  description?: string | null;
}

export interface RestoreRouterSnapshotRequest {
  scope: string;
  forceUnlock?: boolean;
}

export type MediaTransportStatus =
  | 'Unknown'
  | 'Stopped'
  | 'Playing'
  | 'Recording'
  | 'Preview'
  | 'Shuttle';

export interface StorageSlotInfo {
  slotId: number;
  status: string;
  volumeName?: string | null;
  recordingTimeSeconds: number;
  videoFormat?: string | null;
}

export interface MediaClipInfo {
  clipId: number;
  name: string;
  startTimecode: string;
  duration: string;
}

export interface MediaRecorderState {
  deviceId: string;
  status: MediaTransportStatus;
  speed: number;
  activeSlotId?: number | null;
  activeClipId?: number | null;
  timecode: string;
  videoFormat?: string | null;
  modelName?: string | null;
  slots: StorageSlotInfo[];
  clips: MediaClipInfo[];
  updatedAt: string;
}

export interface MediaRecorderStateChangedEvent {
  deviceId: string;
  state: MediaRecorderState;
  occurredAt: string;
}

export type NotificationChannelKind =
  | 'WebhookGeneric'
  | 'Slack'
  | 'Teams'
  | 'Discord'
  | 'SyslogUdp';

export interface NotificationChannelDto {
  id: string;
  name: string;
  kind: NotificationChannelKind;
  maskedTarget: string;
  port?: number | null;
  minSeverity: AlarmSeverity;
  suppressDownstream: boolean;
  cooldownSeconds: number;
  enabled: boolean;
  updatedAt: string;
}

export interface UpsertNotificationChannelRequest {
  id?: string | null;
  name: string;
  kind: NotificationChannelKind;
  targetUrlOrHost?: string | null;
  port?: number | null;
  minSeverity: AlarmSeverity;
  suppressDownstream: boolean;
  cooldownSeconds: number;
  enabled: boolean;
}

export interface NotificationDeliveryResult {
  channelId: string;
  succeeded: boolean;
  message?: string | null;
  deliveredAt: string;
}

export type AvailabilityWindow = '1h' | '24h' | '7d';

export interface DeviceAvailabilitySummary {
  deviceId: string;
  deviceName: string;
  uptimePercent: number;
  downtimeSeconds: number;
  criticalAlarmCount: number;
  connectionState: ConnectionState;
}

export interface AvailabilityMetricsReport {
  window: AvailabilityWindow;
  generatedAt: string;
  overallUptimePercent: number;
  devices: DeviceAvailabilitySummary[];
}

export interface SimulatorDaemonInstance {
  id: string;
  protocol: string;
  bindAddress: string;
  port: number;
  isListening: boolean;
  connectedClientCount: number;
  extraLatencyMs: number;
  forceNak: boolean;
  timeoutNoAck: boolean;
  packetLossPercent: number;
  summary: string;
}

export interface SimulatorDaemonStatus {
  available: boolean;
  instances: SimulatorDaemonInstance[];
  error?: string | null;
}

export interface SimulatorWireLogEntry {
  seq: number;
  timestamp: string;
  direction: string;
  remote: string;
  summary: string;
  rawPreview?: string | null;
  latencyMs?: number | null;
}

export interface SimulatorWireLogPage {
  instanceId: string;
  latestSeq: number;
  entries: SimulatorWireLogEntry[];
}

export interface SimulatorFaultPayload {
  faultType:
    | 'drop_connection'
    | 'resume'
    | 'latency'
    | 'force_nak'
    | 'timeout_no_ack'
    | 'packet_loss'
    | 'signal_loss'
    | 'clear';
  latencyMs?: number;
  inputIndex?: number;
  enabled?: boolean;
  percent?: number;
}

export interface SwitchPlantModeRequest {
  targetMode: DeviceOperationMode;
  deviceIds?: string[] | null;
  dryRun?: boolean;
}

export interface PlantModeChangeItem {
  deviceId: string;
  name: string;
  driverType: string;
  previousMode: DeviceOperationMode;
  nextMode: DeviceOperationMode;
  targetEndpoint?: string | null;
  applied: boolean;
  skippedReason?: string | null;
}

export interface SwitchPlantModeResult {
  dryRun: boolean;
  targetMode: DeviceOperationMode;
  items: PlantModeChangeItem[];
}

export type IntercomLedState =
  | 'Off'
  | 'GreenFixed'
  | 'RedFixed'
  | 'GreenBlink'
  | 'RedBlink';

export interface IntercomKeyState {
  index: number;
  label: string;
  pressed: boolean;
  ledState: IntercomLedState;
}

export interface IntercomPanelState {
  deviceId: string;
  panelName: string;
  panelModel: string;
  keyCount: number;
  keys: IntercomKeyState[];
  audioStreamActive: boolean;
  rxAudioLevelDbfs?: number | null;
  updatedAt?: string | null;
}

export interface IntercomStateChangedEvent {
  deviceId: string;
  state: IntercomPanelState;
  occurredAt: string;
  previousState?: IntercomPanelState | null;
}

export interface SetIntercomKeyRequest {
  pressed: boolean;
}

export type DrcSeverity = 'Info' | 'Warning' | 'Error';

export interface DrcFinding {
  ruleCode: string;
  severity: DrcSeverity;
  topologyId: string;
  topologyName: string;
  message: string;
  nodeId?: string | null;
  edgeId?: string | null;
  suggestion?: string | null;
}

export interface TopologyDrcReport {
  errorCount: number;
  warningCount: number;
  infoCount: number;
  findings: DrcFinding[];
  generatedAt: string;
}

export type MibObjectKind = 'Node' | 'Scalar' | 'Table' | 'Row' | 'Column' | 'Notification';
export type SnmpDataType = 'String' | 'Integer' | 'Double' | 'Boolean' | 'TimeTicks' | 'Enum';
export type SnmpQueryMode = 'Get' | 'Walk';
export type SnmpAlarmCondition =
  | 'Equals'
  | 'NotEquals'
  | 'GreaterThan'
  | 'LessThan'
  | 'GreaterThanOrEqual'
  | 'LessThanOrEqual';

export interface MibParsedNode {
  name: string;
  oid: string;
  moduleName: string;
  kind: MibObjectKind;
  suggestedDataType: SnmpDataType;
  suggestedQueryMode: SnmpQueryMode;
  syntax?: string | null;
  unit?: string | null;
  description?: string | null;
  enumMap?: Record<string, string> | null;
}

export interface MibParseResult {
  modules: string[];
  nodes: MibParsedNode[];
  warnings: string[];
  missingModules?: string[];
}

export interface MibLibraryEntry {
  fileName: string;
  moduleName: string;
  sizeBytes: number;
  updatedAt: string;
}

export type PanelLayoutMode = 'Grid' | 'Canvas';
export type PanelScope = 'Device' | 'Global';
export type CustomWidgetType =
  | 'KpiGauge'
  | 'TimeseriesChart'
  | 'DataTable'
  | 'AlarmLed'
  | 'ActionButton'
  | 'RouterMini'
  | 'GroupFrame'
  | 'SectionHeader'
  | 'ClockWidget'
  | 'NavLinkButton'
  | 'HealthHeartbeat'
  | 'SignalPathMini'
  | 'PowerSummary'
  | 'SwitchPortStrip'
  | 'DualAreaChart';

export interface CustomWidgetBinding {
  deviceId?: string | null;
  parameterId?: string | null;
  parameterPrefix?: string | null;
  actionName?: string | null;
  salvoId?: string | null;
  keyIndex?: number | null;
  outputIndices?: number[] | null;
  inputIndices?: number[] | null;
  secondaryDeviceId?: string | null;
  secondaryParameterId?: string | null;
  portPrefix?: string | null;
  portCount?: number | null;
  criticalPorts?: number[] | null;
  portIndex?: number | null;
  portDirection?: string | null;
  navTargetView?: string | null;
  navTargetPanelId?: string | null;
  navTargetDeviceId?: string | null;
}

export type TableCellSourceType = 'StaticText' | 'DeviceParameter' | 'DeviceProperty';
export type TableCellDisplayMode = 'Value' | 'ConditionalText' | 'Led';
export type TableConditionOperator =
  | 'Equals'
  | 'NotEquals'
  | 'GreaterThan'
  | 'GreaterOrEqual'
  | 'LessThan'
  | 'LessOrEqual'
  | 'Contains';
export type TableLedTone = 'Off' | 'Ok' | 'Warning' | 'Critical';

export interface CustomTableConditionRule {
  operator: TableConditionOperator;
  value: string;
  text?: string | null;
  ledTone?: TableLedTone | null;
  color?: string | null;
}

export interface CustomTableCellDefinition {
  sourceType: TableCellSourceType;
  staticText?: string | null;
  deviceId?: string | null;
  parameterId?: string | null;
  propertyKey?: string | null;
  displayMode: TableCellDisplayMode;
  unit?: string | null;
  defaultLedTone?: TableLedTone | null;
  defaultText?: string | null;
  rules?: CustomTableConditionRule[] | null;
}

export interface CustomTableRowDefinition {
  id: string;
  cells: CustomTableCellDefinition[];
}

export interface CustomTableColumnDefinition {
  id: string;
  header: string;
  width?: string | null;
}

export interface CustomWidgetDefinition {
  id: string;
  type: CustomWidgetType;
  title: string;
  binding: CustomWidgetBinding;
  colSpan: number;
  rowSpan: number;
  x: number;
  y: number;
  width: number;
  height: number;
  minValue?: number | null;
  maxValue?: number | null;
  warningThreshold?: number | null;
  criticalThreshold?: number | null;
  unit?: string | null;
  color?: string | null;
  commandArgumentsJson?: string | null;
  tableColumns?: CustomTableColumnDefinition[] | null;
  tableRows?: CustomTableRowDefinition[] | null;
  timezoneMode?: string | null;
  showSeconds?: boolean | null;
  showDate?: boolean | null;
  textSize?: string | null;
  textAlign?: string | null;
  subtitle?: string | null;
}

export interface CustomPanelDefinition {
  id: string;
  name: string;
  scope: PanelScope;
  layoutMode: PanelLayoutMode;
  deviceId?: string | null;
  blueprintId?: string | null;
  isTemplate: boolean;
  viewOrder: number;
  description?: string | null;
  widgets: CustomWidgetDefinition[];
  updatedAt?: string | null;
}

export interface SnmpAlarmRule {
  condition: SnmpAlarmCondition;
  threshold: string;
  severity: AlarmSeverity;
  message: string;
  code?: string | null;
}

export interface SnmpMetricDefinition {
  id: string;
  name: string;
  oid: string;
  mode: SnmpQueryMode;
  dataType: SnmpDataType;
  scale?: number;
  offset?: number;
  unit?: string | null;
  enumMap?: Record<string, string> | null;
  alarmRule?: SnmpAlarmRule | null;
  portIndex?: number | null;
  portDirection?: RouterPortDirection | null;
}

export interface SnmpTrapDefinition {
  trapOid: string;
  name: string;
  severity: AlarmSeverity;
  message: string;
  code?: string | null;
}

export interface SnmpProfile {
  profileId: string;
  name: string;
  deviceType: string;
  vendor?: string | null;
  version: string;
  defaultPort: number;
  pollIntervalSeconds: number;
  metrics: SnmpMetricDefinition[];
  traps?: SnmpTrapDefinition[];
}
