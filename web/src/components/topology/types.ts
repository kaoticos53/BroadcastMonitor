import type { Edge, Node } from '@xyflow/react';
import type {
  BoundaryPortRef,
  ConnectionState,
  PortHardwareStatus,
  PortLabelMode,
  PortMediaType,
  RouterLockOwnership,
  RouterPortDirection,
  SerialPortDirection,
  SignalPresence,
  SignalType,
  TopologyNodeKind,
} from '../../types/broadcast';
import type { PortHoverAnchor, PortHoverTarget } from '../../hooks/usePortTelemetryHover';
import type { BusEdgeLayoutMeta, RoutedWireResult } from '../../utils/busRouting';

export type NodeHealth = 'connected' | 'warning' | 'critical';

export const DEV_IN_HANDLE = 'dev-in';
export const DEV_OUT_HANDLE = 'dev-out';

export const BANK_SIZE = 20;
export const LARGE_NODE_PORT_THRESHOLD = 24;

export type PortGroup =
  | 'video'
  | 'monitoring'
  | 'ref'
  | 'dante'
  | 'aes'
  | 'analog'
  | 'ethernet'
  | 'ocp'
  | 'serial'
  | 'tally'
  | 'power'
  | 'aux';

export const PORT_GROUP_META: { key: PortGroup; title: string }[] = [
  { key: 'video', title: 'SDI' },
  { key: 'monitoring', title: 'MON OUT' },
  { key: 'ref', title: 'REF IN' },
  { key: 'dante', title: 'DANTE' },
  { key: 'aes', title: 'AES/EBU' },
  { key: 'analog', title: 'ANALOG' },
  { key: 'ethernet', title: 'ETHERNET' },
  { key: 'ocp', title: 'OCP' },
  { key: 'serial', title: 'RS-422 (DB9)' },
  { key: 'tally', title: 'TALLY / UMD' },
  { key: 'power', title: 'POWER' },
  { key: 'aux', title: 'AUX' },
];

export function inputPortHandleId(index: number, group: PortGroup = 'video'): string {
  if (group === 'serial') return `in-ser-${index}`;
  if (group === 'aux' || group === 'ref' || group === 'dante' || group === 'aes' || group === 'analog' || group === 'ethernet' || group === 'ocp' || group === 'power') {
    return `in-aux-${index}`;
  }
  return `in-${index}`;
}

export function outputPortHandleId(index: number, group: PortGroup = 'video'): string {
  if (group === 'monitoring') return `out-mon-${index}`;
  if (group === 'serial') return `out-ser-${index}`;
  if (group === 'aux' || group === 'ref' || group === 'dante' || group === 'aes' || group === 'analog' || group === 'ethernet' || group === 'ocp' || group === 'power') {
    return `out-aux-${index}`;
  }
  return `out-${index}`;
}

export function boundaryInHandleId(boundaryPortId: string): string {
  return `bp-in-${boundaryPortId}`;
}

export function boundaryOutHandleId(boundaryPortId: string): string {
  return `bp-out-${boundaryPortId}`;
}

export function parseBoundaryHandleId(
  handleId?: string | null,
): { direction: 'in' | 'out'; boundaryPortId: string } | null {
  if (!handleId) return null;
  if (handleId.startsWith('bp-in-') && handleId.length > 6) {
    return { direction: 'in', boundaryPortId: handleId.slice(6) };
  }
  if (handleId.startsWith('bp-out-') && handleId.length > 7) {
    return { direction: 'out', boundaryPortId: handleId.slice(7) };
  }
  return null;
}

export function groupFromLevel(level?: string | null): PortGroup {
  const lower = (level ?? '').trim().toLowerCase();
  if (lower === 'monitoring') return 'monitoring';
  if (lower === 'serial') return 'serial';
  if (lower === 'aux') return 'aux';
  if (lower === 'ref' || lower === 'reference') return 'ref';
  if (lower === 'dante') return 'dante';
  if (lower === 'aes') return 'aes';
  if (lower === 'analog') return 'analog';
  if (lower === 'ethernet') return 'ethernet';
  if (lower === 'ocp') return 'ocp';
  if (lower === 'tally') return 'tally';
  if (lower === 'power') return 'power';
  return 'video';
}

export function levelFromGroup(group: PortGroup): string {
  if (group === 'monitoring') return 'Monitoring';
  if (group === 'serial') return 'Serial';
  if (group === 'dante' || group === 'aes' || group === 'analog') return 'Audio';
  if (group === 'ref') return 'Reference';
  if (group === 'ethernet' || group === 'ocp') return 'Control';
  if (group === 'power') return 'Power';
  return 'Video';
}

export function parsePortHandleId(
  handleId?: string | null,
): { direction: 'in' | 'out'; index: number; group: PortGroup; level: string } | null {
  if (!handleId) return null;
  if (handleId.startsWith('in-ser-')) {
    const num = Number(handleId.slice(7));
    return Number.isInteger(num) && num >= 0 ? { direction: 'in', index: num, group: 'serial', level: 'Serial' } : null;
  }
  if (handleId.startsWith('in-aux-')) {
    const num = Number(handleId.slice(7));
    return Number.isInteger(num) && num >= 0 ? { direction: 'in', index: num, group: 'aux', level: 'Video' } : null;
  }
  if (handleId.startsWith('out-aux-')) {
    const num = Number(handleId.slice(8));
    return Number.isInteger(num) && num >= 0 ? { direction: 'out', index: num, group: 'aux', level: 'Video' } : null;
  }
  if (handleId.startsWith('out-mon-')) {
    const num = Number(handleId.slice(8));
    return Number.isInteger(num) && num >= 0 ? { direction: 'out', index: num, group: 'monitoring', level: 'Monitoring' } : null;
  }
  if (handleId.startsWith('out-ser-')) {
    const num = Number(handleId.slice(8));
    return Number.isInteger(num) && num >= 0 ? { direction: 'out', index: num, group: 'serial', level: 'Serial' } : null;
  }
  if (handleId.startsWith('in-')) {
    const num = Number(handleId.slice(3));
    return Number.isInteger(num) && num >= 0 ? { direction: 'in', index: num, group: 'video', level: 'Video' } : null;
  }
  if (handleId.startsWith('out-')) {
    const num = Number(handleId.slice(4));
    return Number.isInteger(num) && num >= 0 ? { direction: 'out', index: num, group: 'video', level: 'Video' } : null;
  }
  return null;
}

export function portGroupFromMedia(media?: PortMediaType): PortGroup {
  switch (media) {
    case 'Genlock':
    case 'Ptp':
      return 'ref';
    case 'Dante':
      return 'dante';
    case 'AesAudio':
      return 'aes';
    case 'Madi':
      return 'analog';
    case 'EthernetControl':
      return 'ethernet';
    case 'Rs422':
    case 'Rs232':
      return 'serial';
    case 'TslUmd':
      return 'tally';
    case 'AcPower':
      return 'power';
    case 'UsbVideo':
    case 'Gpi':
      return 'aux';
    default:
      return 'video';
  }
}

export function formatPortConnectorPill(
  status?: PortHardwareStatus,
  mediaType?: PortMediaType,
): { text: string; cls: string; title: string } | null {
  if (mediaType === 'Rs422' || mediaType === 'Rs232') {
    return { text: 'DB9', cls: 'port-hw-db9', title: 'D-Sub 9-pin (DB9) Serial' };
  }
  if (status === 'Bnc') return { text: 'BNC', cls: 'port-hw-bnc', title: 'BNC Coaxial SDI' };
  if (status === 'Optical') return { text: 'OPT', cls: 'port-hw-opt', title: 'Optical Fiber SFP' };
  if (status === 'None') return { text: 'NONE', cls: 'port-hw-none', title: 'No Module Installed' };
  return null;
}

export function formatSerialDirPill(dir?: SerialPortDirection): { text: string; cls: string } | null {
  if (dir === 'Control') return { text: 'CTRL', cls: 'port-dir-ctrl' };
  if (dir === 'Slave') return { text: 'SLV', cls: 'port-dir-slv' };
  if (dir === 'Auto') return { text: 'AUTO', cls: 'port-dir-auto' };
  return null;
}

export interface InputPortDisplay {
  index: number;
  label: string;
  group: PortGroup;
  handleId: string;
  isConnected?: boolean;
  tallyColor?: string;
  mediaType?: PortMediaType;
  mediaLabel?: string;
  hardwareStatus?: PortHardwareStatus;
  tracedSourceLabel?: string;
  labelMode?: PortLabelMode;
  isLostOrImpacted?: boolean;
  liveSignalName?: string | null;
}

export interface OutputPortDisplay {
  index: number;
  label: string;
  group: PortGroup;
  handleId: string;
  isConnected?: boolean;
  isLocked: boolean;
  lockOwnership?: RouterLockOwnership;
  routedSourceLabel?: string;
  mediaType?: PortMediaType;
  mediaLabel?: string;
  hardwareStatus?: PortHardwareStatus;
  serialDirection?: SerialPortDirection;
  tracedSourceLabel?: string;
  labelMode?: PortLabelMode;
  isLostOrImpacted?: boolean;
  liveSignalName?: string | null;
  isSignalOrigin?: boolean;
}

export interface FlowNodeData extends Record<string, unknown> {
  deviceId: string;
  kind: TopologyNodeKind;
  name: string;
  subtitle?: string | null;
  protocol?: string;
  endpoint?: string;
  connectionState?: ConnectionState;
  health: NodeHealth;
  activeAlarms: number;
  criticalAlarms: number;
  warningAlarms: number;
  isRootCause: boolean;
  isImpacted: boolean;
  isTraced: boolean;
  isDimmed: boolean;
  activeRoutesCount: number;
  lockedRoutesCount: number;
  takeMode?: boolean;
  tallyStates: string[];
  kpis: { label: string; value: string }[];
  totalPortCount: number;
  videoBankCount: number;
  activePortFilter: string;
  inputPorts: InputPortDisplay[];
  outputPorts: OutputPortDisplay[];
  // Broadcast CAD metadata
  rackLocation?: string | null;
  patchPanelRef?: string | null;
  brand?: string | null;
  model?: string | null;
  childTopologyId?: string | null;
  boundaryPorts?: BoundaryPortRef[];
  offPageDirection?: RouterPortDirection | null;
  offPageTargetLabel?: string | null;
  offPageSignalName?: string | null;
  linkedTopologyId?: string | null;
  signalType?: SignalType | null;
  roomWidth?: number;
  roomHeight?: number;
  isDropTarget?: boolean;
  // Interactive callbacks
  onDrillDown?: (childTopologyId: string, subsystemNodeId?: string) => void;
  onCreateAndOpenSubdiagram?: (nodeId: string, label: string) => void;
  onJumpToTopology?: (topologyId: string) => void;
  onRenameNode?: (nodeId: string, nextLabel: string) => void;
  onAddBoundaryPin?: (subsystemNodeId: string, direction: 'Input' | 'Output') => void;
  onFitRoom?: (roomId: string) => void;
  onPortClick?: (deviceId: string, portIndex: number, isOutputPort: boolean) => void;
  onPortHoverStart?: (target: PortHoverTarget, anchor: PortHoverAnchor) => void;
  onPortHoverEnd?: () => void;
  onChangePortFilter?: (deviceId: string, filter: string) => void;
  onPortContextMenu?: (
    event: React.MouseEvent,
    info: {
      deviceId: string;
      portIndex: number;
      portLabel: string;
      direction: 'Input' | 'Output';
      group: PortGroup;
      portLabelMode?: PortLabelMode;
      isLocked: boolean;
      lockOwnership?: RouterLockOwnership;
    },
  ) => void;
}

export type AnyFlowNode = Node<FlowNodeData, 'device' | 'virtual' | 'group' | 'subsystem' | 'offpage'>;

export interface BroadcastWireEdgeData extends Record<string, unknown> {
  signalType: SignalType;
  wireLabel: string;
  label?: string | null;
  aggregatedSummary?: string | null;
  isMacroEdge?: boolean;
  isImpacted: boolean;
  isTraced: boolean;
  isDimmed: boolean;
  presence?: SignalPresence | null;
  routed?: RoutedWireResult | null;
  busMeta?: BusEdgeLayoutMeta | null;
  stroke: string;
  strokeWidth: number;
  busStrokeWidth: number;
  strokeDasharray?: string;
}

export type BroadcastFlowEdge = Edge<BroadcastWireEdgeData, 'broadcastWire'>;
