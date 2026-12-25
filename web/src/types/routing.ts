import type { RouterPortDirection, TallyState } from './core';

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
