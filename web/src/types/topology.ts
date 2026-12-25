import type { PortMediaType } from './catalog-and-snmp';
import type { Alarm, Parameter, RouterPortDirection, TallyState } from './core';
import type {
  Crosspoint,
  PortHardwareStatus,
  RouterConfigurationSnapshot,
  RouterPort,
  SerialPortDirection,
  UmdUpdate,
} from './routing';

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
