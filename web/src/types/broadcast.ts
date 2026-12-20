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

export interface RouterPort {
  index: number;
  label: string;
  direction: RouterPortDirection;
  level?: string | null;
  isLocked: boolean;
}

export interface Crosspoint {
  deviceId: string;
  destinationIndex: number;
  sourceIndex: number;
  level: string;
  isLocked: boolean;
  updatedAt?: string | null;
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

export interface DeviceConfiguration {
  id: string;
  name: string;
  driverType: string;
  host: string;
  port: number;
  enabled: boolean;
  profilePath?: string | null;
  settingsJson?: string | null;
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

export interface TopologyNodePosition {
  deviceId: string;
  x: number;
  y: number;
}

export interface TopologyEdge {
  id: string;
  sourceDeviceId: string;
  targetDeviceId: string;
  label?: string | null;
}

export interface TopologyLayout {
  nodes: TopologyNodePosition[];
  edges: TopologyEdge[];
  updatedAt: string;
}

export interface SaveTopologyRequest {
  nodes: TopologyNodePosition[];
  edges: TopologyEdge[];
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
