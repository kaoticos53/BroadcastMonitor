import type { DeviceConfiguration, TallyState } from './core';
import type { RoutingSalvo, SalvoEntry } from './routing';
import type {
  PortLabelConfig,
  TopologyEdge,
  TopologyLayout,
  TopologyNodePosition,
} from './topology';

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
