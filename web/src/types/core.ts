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
