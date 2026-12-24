import {
  useCallback,
  useEffect,
  useMemo,
  useRef,
  useState,
  type ChangeEvent,
  type DragEvent,
} from 'react';
import {
  Background,
  BackgroundVariant,
  Controls,
  Handle,
  MarkerType,
  MiniMap,
  Position,
  ReactFlow,
  ReactFlowProvider,
  addEdge,
  useEdgesState,
  useNodesState,
  useReactFlow,
  useUpdateNodeInternals,
  type Connection,
  type NodeProps,
} from '@xyflow/react';
import '@xyflow/react/dist/style.css';
import { API_BASE, apiClient, getAuthToken } from '../services/apiClient';
import { usePortTelemetryHover } from '../hooks/usePortTelemetryHover';
import type {
  Alarm,
  AuthStatus,
  BoundaryMismatch,
  BoundaryPortRef,
  Crosspoint,
  DeviceBlueprint,
  DeviceConfiguration,
  DeviceSummary,
  Parameter,
  PortCompatibilityResult,
  PortLabelMode,
  PortMediaType,
  ResolvedPortLabel,
  RouterConfigurationSnapshot,
  RouterLockOwnership,
  RouterPort,
  SetPortLabelRequest,
  SetSignalStateRequest,
  SetTakeModeRequest,
  SignalEssence,
  SignalProbeResult,
  SignalType,
  TopologyBreadcrumbItem,
  TopologyDrcReport,
  TopologyEdge,
  TopologyLayout,
  TopologyNodeKind,
  TopologyNodePosition,
  TopologySummary,
  TopologyViewLevel,
  UmdUpdate,
} from '../types/broadcast';
import {
  SIGNAL_TYPES,
  computeHierarchicalLayout,
  computeRoomContainerBounds,
  getSignalTypeStyle,
  inferSignalTypeFromPortMedia,
} from '../utils/topologyLayout';
import {
  computeBusLayoutMeta,
  resolveWireLabel,
  type NodeRect,
} from '../utils/busRouting';
import {
  computeMacroEdgeSummary,
  deriveBrandAndModel,
  generateUniqueSubdiagramSlug,
  materializeMissingOffPageConnectors,
  syncSubsystemBoundaries,
} from '../utils/topologyHierarchy';
import {
  encapsulateSelectionIntoSubsystem,
  findContainingRoom,
  findDropSubsystem,
  moveNodeIntoSubsystem,
  type SpatialRect,
} from '../utils/topologyEncapsulation';
import {
  computeFaultImpact,
  resolveLivePortSignal,
  traceSignalPath,
  type TraceTarget,
} from '../utils/signalPath';
import {
  formatPortMediaLabel,
  isSignalTypeCompatibleWithPort,
  validatePortMediaLocal,
} from '../utils/portMedia';
import {
  buildCableScheduleCsv,
  buildTopologySvgString,
  downloadTextFile,
  printTopologySvg,
  sanitizeExportFileName,
} from '../utils/topologyExport';
import {
  TopologyContextMenu,
  type ContextRole,
  type TopologyContextTarget,
} from './TopologyContextMenu';
import { TopologyInspector } from './TopologyInspector';
import { PortSignalTooltip } from './PortSignalTooltip';
import { BroadcastWireEdge } from './topology/BroadcastWireEdge';
import { AutoBusPatchModal } from './topology/AutoBusPatchModal';
import { CanvasQuickAddMenu, type QuickAddSelection } from './topology/CanvasQuickAddMenu';
import { DrcReportDrawer } from './topology/DrcReportDrawer';
import { EquipmentBlockNode } from './topology/EquipmentBlockNode';
import { OffPageConnectorNode } from './topology/OffPageConnectorNode';
import { RoomContainerNode } from './topology/RoomContainerNode';
import { SubsystemBlockNode } from './topology/SubsystemBlockNode';
import { TopologyBreadcrumbs } from './topology/TopologyBreadcrumbs';
import {
  BROADCAST_DRAG_MIME,
  TopologyWorkbenchSidebar,
  type CadDragPayload,
} from './topology/TopologyWorkbenchSidebar';
import {
  BANK_SIZE,
  DEV_IN_HANDLE,
  DEV_OUT_HANDLE,
  LARGE_NODE_PORT_THRESHOLD,
  PORT_GROUP_META,
  boundaryInHandleId,
  boundaryOutHandleId,
  formatPortConnectorPill,
  groupFromLevel,
  inputPortHandleId,
  levelFromGroup,
  outputPortHandleId,
  parseBoundaryHandleId,
  parsePortHandleId,
  portGroupFromMedia,
  type AnyFlowNode,
  type BroadcastFlowEdge,
  type FlowNodeData,
  type InputPortDisplay,
  type NodeHealth,
  type OutputPortDisplay,
  type PortGroup,
} from './topology/types';

export { formatPortConnectorPill };

interface TopologyViewProps {
  devices: DeviceSummary[];
  alarms: Alarm[];
  portsByDevice: Record<string, RouterPort[]>;
  crosspointsByDevice: Record<string, Crosspoint[]>;
  talliesByDevice: Record<string, UmdUpdate[]>;
  parametersByDevice: Record<string, Parameter[]>;
  routerConfigsByDevice: Record<string, RouterConfigurationSnapshot>;
  resolvedPortLabelsByDevice?: Record<string, ResolvedPortLabel[]>;
  signalEssencesByDevice?: Record<string, SignalEssence[]>;
  authStatus: AuthStatus | null;
  kioskMode?: boolean;
  topologyUpdateSeq: number;
  signalEssenceSeq: number;
  telemetryCacheVersion?: number;
  onInspectDevice: (deviceId: string) => void;
  onDeleteDevice?: (deviceId: string) => Promise<void>;
  onOpenVideohubSetup?: (deviceId: string) => void;
  onOpenSimulatorBench?: (deviceId: string) => void;
  onHydrateLiveState: (topologyId?: string) => Promise<void>;
  onQuickRoute?: (
    deviceId: string,
    destinationIndex: number,
    sourceIndex: number,
    level: string,
  ) => Promise<void>;
  onQuickToggleLock?: (
    deviceId: string,
    destinationIndex: number,
    isLocked: boolean,
    level: string,
    forceUnlock?: boolean,
  ) => Promise<void>;
  onQuickSetPortLabel?: (deviceId: string, payload: SetPortLabelRequest) => Promise<void>;
  onQuickConfigurePortLabel?: (
    deviceId: string,
    payload: {
      direction: 'Input' | 'Output';
      portIndex: number;
      level: string;
      fixedLabel: string | null;
      mode: PortLabelMode;
      syncToHardware?: boolean;
    },
  ) => Promise<void>;
  onQuickSetTakeMode?: (deviceId: string, payload: SetTakeModeRequest) => Promise<void>;
  onSetSignalState?: (deviceId: string, payload: SetSignalStateRequest) => Promise<void>;
}

// Tracks in-flight keepalive PUTs across unmount/remount so switching pages never reads stale coordinates.
const pendingTopologySaves = new Map<string, Promise<void>>();

function VirtualFlowNodeComponent({ data, selected }: NodeProps<AnyFlowNode>) {
  const isSource = data.kind === 'VirtualSource';
  const classes = [
    'flow-node',
    'flow-node-virtual',
    isSource ? 'flow-node-virtual-src' : 'flow-node-virtual-dst',
    data.isImpacted ? 'flow-node-impacted' : '',
    data.isTraced ? 'flow-node-traced' : '',
    data.isDimmed ? 'flow-node-dimmed' : '',
    selected ? 'flow-node-selected' : '',
  ]
    .filter(Boolean)
    .join(' ');

  return (
    <div className={classes}>
      {!isSource && (
        <Handle
          type="target"
          position={Position.Left}
          id={DEV_IN_HANDLE}
          className="flow-handle"
        />
      )}
      <div className="flow-node-header">
        <span className="badge badge-info">{isSource ? 'SRC' : 'DST'}</span>
        <span className="flow-node-title">{data.name}</span>
      </div>
      {data.subtitle && <div className="flow-node-endpoint muted">{data.subtitle}</div>}
      <div className="flow-node-meta mono">{data.deviceId}</div>
      {isSource && (
        <Handle
          type="source"
          position={Position.Right}
          id={DEV_OUT_HANDLE}
          className="flow-handle"
        />
      )}
    </div>
  );
}

const NODE_TYPES = {
  device: EquipmentBlockNode,
  virtual: VirtualFlowNodeComponent,
  group: RoomContainerNode,
  subsystem: SubsystemBlockNode,
  offpage: OffPageConnectorNode,
};

const EDGE_TYPES = {
  broadcastWire: BroadcastWireEdge,
};

function resolveNodeType(
  kind?: TopologyNodeKind,
): 'device' | 'virtual' | 'group' | 'subsystem' | 'offpage' {
  if (kind === 'VirtualSource' || kind === 'VirtualDestination') return 'virtual';
  if (kind === 'Group') return 'group';
  if (kind === 'Subsystem') return 'subsystem';
  if (kind === 'OffPageConnector') return 'offpage';
  return 'device';
}

function computeHealth(
  device: DeviceSummary,
  deviceAlarms: Alarm[],
): {
  health: NodeHealth;
  activeAlarms: number;
  criticalAlarms: number;
  warningAlarms: number;
} {
  let activeAlarms = 0;
  let criticalAlarms = 0;
  let warningAlarms = 0;
  let hasAckedCritical = false;

  for (const alarm of deviceAlarms) {
    if (alarm.state === 'Active') {
      activeAlarms += 1;
      if (alarm.severity === 'Critical') criticalAlarms += 1;
      else if (alarm.severity === 'Warning') warningAlarms += 1;
    } else if (alarm.state === 'Acked') {
      if (alarm.severity === 'Critical') hasAckedCritical = true;
      else if (alarm.severity === 'Warning') warningAlarms += 1;
    }
  }

  let health: NodeHealth = 'connected';
  if (
    device.connectionState === 'Disconnected' ||
    device.connectionState === 'Faulted' ||
    criticalAlarms > 0
  ) {
    health = 'critical';
  } else if (
    device.connectionState === 'Connecting' ||
    device.connectionState === 'Reconnecting' ||
    warningAlarms > 0 ||
    hasAckedCritical
  ) {
    health = 'warning';
  }

  return { health, activeAlarms, criticalAlarms, warningAlarms };
}

function defaultGridPosition(index: number): { x: number; y: number } {
  const columns = 3;
  const col = index % columns;
  const row = Math.floor(index / columns);
  return { x: 80 + col * 460, y: 90 + row * 340 };
}

function estimateNodeSize(
  kind: TopologyNodeKind,
  inputPorts: InputPortDisplay[],
  outputPorts: OutputPortDisplay[],
  totalPortCount: number,
  boundaryCount: number,
  roomWidth?: number,
  roomHeight?: number,
): { width: number; height: number } {
  if (kind === 'Group') return { width: roomWidth ?? 460, height: roomHeight ?? 320 };
  if (kind === 'OffPageConnector') return { width: 196, height: 48 };
  if (kind === 'VirtualSource' || kind === 'VirtualDestination') return { width: 220, height: 92 };
  if (kind === 'Subsystem') {
    const rows = Math.max(1, Math.ceil(boundaryCount / 2));
    return { width: 290, height: 124 + rows * 24 };
  }
  let visibleRows = 0;
  let visibleGroups = 0;
  for (const { key } of PORT_GROUP_META) {
    const gi = inputPorts.filter((p) => p.group === key).length;
    const go = outputPorts.filter((p) => p.group === key).length;
    if (gi > 0 || go > 0) {
      visibleGroups += 1;
      visibleRows += Math.max(gi, go);
    }
  }
  const bankBarHeight = totalPortCount >= LARGE_NODE_PORT_THRESHOLD ? 34 : 0;
  return {
    width: 340,
    height: visibleRows > 0 ? 118 + bankBarHeight + visibleGroups * 21 + visibleRows * 24 : 112,
  };
}

export function buildDevicePorts(
  device: DeviceSummary,
  portsByDevice: Record<string, RouterPort[]>,
  crosspointsByDevice: Record<string, Crosspoint[]>,
  talliesByDevice: Record<string, UmdUpdate[]>,
  blueprint?: DeviceBlueprint | null,
  routerConfig?: RouterConfigurationSnapshot | null,
  resolvedPortLabels?: ResolvedPortLabel[],
): { inputPorts: InputPortDisplay[]; outputPorts: OutputPortDisplay[] } {
  const resolvedMap = new Map<string, ResolvedPortLabel>();
  for (const r of resolvedPortLabels ?? []) {
    resolvedMap.set(`${r.direction}|${r.level.toLowerCase()}|${r.portIndex}`, r);
  }
  const getResolved = (direction: 'Input' | 'Output', level: string, index: number) =>
    resolvedMap.get(`${direction}|${level.toLowerCase()}|${index}`);
  const bpPorts = blueprint?.ports ?? [];
  const isNonVideoMedia = (m?: PortMediaType) =>
    m === 'Genlock' ||
    m === 'Ptp' ||
    m === 'AcPower' ||
    m === 'UsbVideo' ||
    m === 'EthernetControl' ||
    m === 'Rs232' ||
    m === 'Rs422';
  const findBpPort = (direction: 'Input' | 'Output', index: number) =>
    bpPorts.find(
      (p) => p.direction === direction && p.index === index && !isNonVideoMedia(p.mediaType),
    );

  const routerPorts = portsByDevice[device.id] ?? [];
  if (device.capabilities.includes('RouterControl') || routerPorts.length > 0) {
    const inputs = routerPorts
      .filter((p) => p.direction === 'Input')
      .sort((a, b) => a.index - b.index);
    const outputs = routerPorts
      .filter((p) => p.direction === 'Output')
      .sort((a, b) => a.index - b.index);

    const inputLabelByIndex = new Map(inputs.map((p) => [p.index, p.label]));
    const xpts = crosspointsByDevice[device.id] ?? [];
    const routedByKey = new Map<
      string,
      { sourceIndex: number; isLocked: boolean; lockOwnership?: RouterLockOwnership }
    >();
    for (const cp of xpts) {
      routedByKey.set(`${cp.level.toLowerCase()}:${cp.destinationIndex}`, {
        sourceIndex: cp.sourceIndex,
        isLocked: cp.isLocked,
        lockOwnership: cp.lockOwnership,
      });
    }

    const inputDisplays: InputPortDisplay[] = inputs.map((p) => {
      const group = groupFromLevel(p.level);
      const level = p.level || levelFromGroup(group);
      const resolved = getResolved('Input', level, p.index);
      const bpPort = group === 'video' ? findBpPort('Input', p.index) : undefined;
      const hwStatus =
        group === 'video' ? routerConfig?.videoInputStatuses[String(p.index)] : undefined;
      const mediaType: PortMediaType | undefined =
        group === 'serial'
          ? 'Rs422'
          : hwStatus === 'Optical'
            ? 'OpticalSdi'
            : bpPort?.mediaType;
      return {
        index: p.index,
        label: resolved?.effectiveLabel ?? p.label,
        group,
        handleId: inputPortHandleId(p.index, group),
        mediaType,
        mediaLabel: formatPortMediaLabel(mediaType) || undefined,
        hardwareStatus: hwStatus,
        tracedSourceLabel: resolved?.tracedSourceLabel ?? undefined,
        labelMode: resolved?.mode,
        isLostOrImpacted: resolved?.isLostOrImpacted,
      };
    });

    const hasLiveSerial = outputs.some((p) => (p.level ?? '').toLowerCase() === 'serial');

    const outputDisplays: OutputPortDisplay[] = outputs.map((p) => {
      const lvl = (p.level ?? 'Video').toLowerCase();
      const group: PortGroup =
        lvl === 'monitoring' ? 'monitoring' : lvl === 'serial' ? 'serial' : 'video';
      const route = routedByKey.get(`${lvl}:${p.index}`);
      const srcLabel =
        route !== undefined
          ? inputLabelByIndex.get(route.sourceIndex) ?? `In ${route.sourceIndex}`
          : undefined;
      const cfgLock =
        group === 'monitoring'
          ? routerConfig?.monitoringOutputLocks[String(p.index)]
          : group === 'serial'
            ? routerConfig?.serialPortLocks[String(p.index)]
            : routerConfig?.videoOutputLocks[String(p.index)];
      const lockOwnership = cfgLock ?? route?.lockOwnership ?? p.lockOwnership;
      const isLocked =
        lockOwnership !== undefined
          ? lockOwnership !== 'Unlocked'
          : p.isLocked || route?.isLocked === true;
      const bpPort = group === 'video' ? findBpPort('Output', p.index) : undefined;
      const hwStatus =
        group === 'video' ? routerConfig?.videoOutputStatuses[String(p.index)] : undefined;
      const mediaType: PortMediaType | undefined =
        group === 'serial'
          ? 'Rs422'
          : hwStatus === 'Optical'
            ? 'OpticalSdi'
            : bpPort?.mediaType;
      const serialDirection =
        group === 'serial' ? routerConfig?.serialPortDirections[String(p.index)] : undefined;
      const resolved = getResolved('Output', p.level || levelFromGroup(group), p.index);

      return {
        index: p.index,
        label: resolved?.effectiveLabel ?? p.label,
        group,
        handleId: outputPortHandleId(p.index, group),
        isLocked,
        lockOwnership,
        routedSourceLabel: srcLabel,
        mediaType,
        mediaLabel: formatPortMediaLabel(mediaType) || undefined,
        hardwareStatus: hwStatus,
        serialDirection,
        tracedSourceLabel: resolved?.tracedSourceLabel ?? undefined,
        labelMode: resolved?.mode,
        isLostOrImpacted: resolved?.isLostOrImpacted,
      };
    });

    for (const bpPort of bpPorts) {
      const isAuxMedia =
        bpPort.mediaType === 'Genlock' ||
        bpPort.mediaType === 'Ptp' ||
        bpPort.mediaType === 'AcPower' ||
        bpPort.mediaType === 'UsbVideo' ||
        bpPort.mediaType === 'EthernetControl' ||
        bpPort.mediaType === 'Rs232' ||
        (bpPort.mediaType === 'Rs422' && !hasLiveSerial);
      if (!isAuxMedia) continue;

      const group = portGroupFromMedia(bpPort.mediaType);
      if (bpPort.direction === 'Input') {
        inputDisplays.push({
          index: bpPort.index,
          label: bpPort.label,
          group,
          handleId: inputPortHandleId(bpPort.index, group),
          mediaType: bpPort.mediaType,
          mediaLabel: formatPortMediaLabel(bpPort.mediaType) || undefined,
        });
      } else {
        outputDisplays.push({
          index: bpPort.index,
          label: bpPort.label,
          group,
          handleId: outputPortHandleId(bpPort.index, group),
          isLocked: false,
          mediaType: bpPort.mediaType,
          mediaLabel: formatPortMediaLabel(bpPort.mediaType) || undefined,
        });
      }
    }

    return { inputPorts: inputDisplays, outputPorts: outputDisplays };
  }

  const tallies = talliesByDevice[device.id] ?? [];
  if (device.capabilities.includes('TallyDisplay') || tallies.length > 0) {
    const sorted = [...tallies].sort((a, b) =>
      a.screen !== b.screen ? a.screen - b.screen : a.index - b.index,
    );
    return {
      inputPorts: sorted.map((t) => {
        const tallyColor =
          t.leftTally !== 'Off' ? t.leftTally : t.rightTally !== 'Off' ? t.rightTally : undefined;
        const resolved = getResolved('Input', 'Video', t.index);
        return {
          index: t.index,
          label: resolved?.effectiveLabel || t.text || `UMD ${t.index}`,
          group: 'video',
          handleId: inputPortHandleId(t.index, 'video'),
          tallyColor,
          mediaType: 'TslUmd',
          mediaLabel: 'TSL',
          tracedSourceLabel: resolved?.tracedSourceLabel ?? undefined,
          labelMode: resolved?.mode,
          isLostOrImpacted: resolved?.isLostOrImpacted,
        };
      }),
      outputPorts: [],
    };
  }

  if (bpPorts.length > 0) {
    return {
      inputPorts: bpPorts
        .filter((p) => p.direction === 'Input')
        .sort((a, b) => a.index - b.index)
        .map((p) => {
          const group = portGroupFromMedia(p.mediaType);
          const resolved = group === 'video' ? getResolved('Input', 'Video', p.index) : undefined;
          return {
            index: p.index,
            label: resolved?.effectiveLabel ?? p.label,
            group,
            handleId: inputPortHandleId(p.index, group),
            mediaType: p.mediaType,
            mediaLabel: formatPortMediaLabel(p.mediaType) || undefined,
            tracedSourceLabel: resolved?.tracedSourceLabel ?? undefined,
            labelMode: resolved?.mode,
            isLostOrImpacted: resolved?.isLostOrImpacted,
          };
        }),
      outputPorts: bpPorts
        .filter((p) => p.direction === 'Output')
        .sort((a, b) => a.index - b.index)
        .map((p) => {
          const group = portGroupFromMedia(p.mediaType);
          const resolved = group === 'video' ? getResolved('Output', 'Video', p.index) : undefined;
          return {
            index: p.index,
            label: resolved?.effectiveLabel ?? p.label,
            group,
            handleId: outputPortHandleId(p.index, group),
            isLocked: false,
            mediaType: p.mediaType,
            mediaLabel: formatPortMediaLabel(p.mediaType) || undefined,
            tracedSourceLabel: resolved?.tracedSourceLabel ?? undefined,
            labelMode: resolved?.mode,
            isLostOrImpacted: resolved?.isLostOrImpacted,
          };
        }),
    };
  }

  if (device.capabilities.includes('SignalSourceProvider')) {
    const resolved = getResolved('Output', 'Video', 0);
    return {
      inputPorts: [],
      outputPorts: [
        {
          index: 0,
          label: resolved?.effectiveLabel ?? 'SDI OUT 1',
          group: 'video',
          handleId: outputPortHandleId(0, 'video'),
          isLocked: false,
          mediaType: 'Sdi3G',
          mediaLabel: '3G-SDI',
          tracedSourceLabel: resolved?.tracedSourceLabel ?? undefined,
          labelMode: resolved?.mode,
          isLostOrImpacted: resolved?.isLostOrImpacted,
        },
      ],
    };
  }

  return { inputPorts: [], outputPorts: [] };
}

function extractTopKpis(params: Parameter[]): { label: string; value: string }[] {
  const result: { label: string; value: string }[] = [];
  for (const param of params) {
    if (!param.isValid) continue;
    if (typeof param.value === 'number' && Number.isFinite(param.value)) {
      const formatted = Number.isInteger(param.value)
        ? String(param.value)
        : param.value.toFixed(1);
      result.push({
        label: param.name.length > 10 ? param.id.slice(0, 10) : param.name,
        value: param.unit ? `${formatted}${param.unit}` : formatted,
      });
    }
    if (result.length >= 2) break;
  }
  return result;
}

function TopologyViewInner({
  devices,
  alarms,
  portsByDevice,
  crosspointsByDevice,
  talliesByDevice,
  parametersByDevice,
  routerConfigsByDevice,
  resolvedPortLabelsByDevice,
  signalEssencesByDevice,
  authStatus,
  kioskMode = false,
  topologyUpdateSeq,
  signalEssenceSeq,
  telemetryCacheVersion = 0,
  onInspectDevice,
  onDeleteDevice,
  onOpenVideohubSetup,
  onOpenSimulatorBench,
  onHydrateLiveState,
  onQuickRoute,
  onQuickToggleLock,
  onQuickSetPortLabel,
  onQuickConfigurePortLabel,
  onQuickSetTakeMode,
  onSetSignalState,
}: TopologyViewProps) {
  const { screenToFlowPosition, fitView } = useReactFlow();
  const updateNodeInternals = useUpdateNodeInternals();
  const [nodes, setNodes, onNodesChange] = useNodesState<AnyFlowNode>([]);
  const [edges, setEdges, onEdgesChange] = useEdgesState<BroadcastFlowEdge>([]);

  const [topologies, setTopologies] = useState<TopologySummary[]>([]);
  const [activeTopologyId, setActiveTopologyId] = useState('default');
  const [activeTopologyName, setActiveTopologyName] = useState('Default');
  const [activeTopologyDescription, setActiveTopologyDescription] = useState<string | null>(null);
  const [parentTopologyId, setParentTopologyId] = useState<string | null>(null);
  const [activeViewLevel, setActiveViewLevel] = useState<TopologyViewLevel>('Detail');
  const [breadcrumbs, setBreadcrumbs] = useState<TopologyBreadcrumbItem[]>([]);
  const [hierarchyMismatches, setHierarchyMismatches] = useState<BoundaryMismatch[]>([]);

  const [virtualNodes, setVirtualNodes] = useState<TopologyNodePosition[]>([]);
  const [deviceNodeMetas, setDeviceNodeMetas] = useState<Map<string, TopologyNodePosition>>(new Map());
  const [edgeMetas, setEdgeMetas] = useState<TopologyEdge[]>([]);

  const [loaded, setLoaded] = useState(false);
  const [dirty, setDirty] = useState(false);
  const [saving, setSaving] = useState(false);
  const [autoSaveStatus, setAutoSaveStatus] = useState<'saved' | 'pending' | 'saving' | 'error'>('saved');
  const [error, setError] = useState<string | null>(null);
  const [toast, setToast] = useState<{ message: string; openChildId?: string } | null>(null);
  const [lastSavedAt, setLastSavedAt] = useState<string | null>(null);
  const [externalUpdatePending, setExternalUpdatePending] = useState(false);

  const [workbenchOpen, setWorkbenchOpen] = useState(!kioskMode);
  const [inspectorOpen, setInspectorOpen] = useState(true);
  const [selectedNodeId, setSelectedNodeId] = useState<string | null>(null);
  const [selectedEdgeId, setSelectedEdgeId] = useState<string | null>(null);
  const [showImpact, setShowImpact] = useState(true);
  const [busMode, setBusMode] = useState(true);
  const [traceMode, setTraceMode] = useState(false);
  const [traceTarget, setTraceTarget] = useState<TraceTarget | null>(null);
  const [catalog, setCatalog] = useState<DeviceBlueprint[]>([]);
  const [deviceConfigs, setDeviceConfigs] = useState<DeviceConfiguration[]>([]);
  const [linkValidation, setLinkValidation] = useState<PortCompatibilityResult | null>(null);
  const [edgeSignals, setEdgeSignals] = useState<Record<string, SignalEssence | null>>({});
  const [probeResult, setProbeResult] = useState<SignalProbeResult | null>(null);
  const [portFilterByDevice, setPortFilterByDevice] = useState<Record<string, string>>({});
  const [isDraggingNode, setIsDraggingNode] = useState(false);
  const [dragSaveSeq, setDragSaveSeq] = useState(0);
  const [isUninitializedDefault, setIsUninitializedDefault] = useState(false);
  const [renamingActiveSheet, setRenamingActiveSheet] = useState(false);
  const [activeSheetNameDraft, setActiveSheetNameDraft] = useState('');
  const [drcOpen, setDrcOpen] = useState(false);
  const [drcLoading, setDrcLoading] = useState(false);
  const [drcReport, setDrcReport] = useState<TopologyDrcReport | null>(null);
  const [drcError, setDrcError] = useState<string | null>(null);
  const [autoBusOpen, setAutoBusOpen] = useState(false);
  const [dropTargetSubsystemId, setDropTargetSubsystemId] = useState<string | null>(null);
  const [dropTargetRoomId, setDropTargetRoomId] = useState<string | null>(null);
  const [encapsulateDraftName, setEncapsulateDraftName] = useState('');
  const [encapsulateModalOpen, setEncapsulateModalOpen] = useState(false);
  const [quickAddMenu, setQuickAddMenu] = useState<{
    screenX: number;
    screenY: number;
    flowX: number;
    flowY: number;
  } | null>(null);
  const [contextMenu, setContextMenu] = useState<{
    x: number;
    y: number;
    target: TopologyContextTarget;
  } | null>(null);

  const effectiveRole: ContextRole = !authStatus?.authEnabled
    ? 'Admin'
    : authStatus.role === 'Admin'
      ? 'Admin'
      : authStatus.role === 'Operator'
        ? 'Operator'
        : 'Viewer';

  const savedPositionsRef = useRef<Map<string, { x: number; y: number }>>(new Map());
  const forceApplySavedPositionsRef = useRef(false);
  const fileInputRef = useRef<HTMLInputElement | null>(null);
  const canvasWrapRef = useRef<HTMLDivElement | null>(null);
  const lastSeqRef = useRef(topologyUpdateSeq);
  const traceModeRef = useRef(traceMode);
  traceModeRef.current = traceMode;

  const canEdit = !kioskMode && (!authStatus?.authEnabled || authStatus.role === 'Admin');
  const canOperate =
    !kioskMode &&
    (!authStatus?.authEnabled || authStatus.role === 'Operator' || authStatus.role === 'Admin');

  const showToast = useCallback((message: string, openChildId?: string) => {
    setToast({ message, openChildId });
  }, []);

  useEffect(() => {
    if (!toast) return;
    const t = window.setTimeout(() => setToast(null), 5500);
    return () => window.clearTimeout(t);
  }, [toast]);

  const portHover = usePortTelemetryHover({
    topologyId: activeTopologyId,
    disabled: kioskMode || isDraggingNode || Boolean(contextMenu) || Boolean(quickAddMenu),
    cacheVersion: telemetryCacheVersion,
  });

  const handlePortClick = useCallback(
    (deviceId: string, portIndex: number, isOutputPort: boolean) => {
      if (!traceModeRef.current) return;
      setSelectedNodeId(deviceId);
      setSelectedEdgeId(null);
      setTraceTarget({
        kind: 'node',
        nodeId: deviceId,
        portIndex,
        isOutputPort,
        level: 'Video',
      });
    },
    [],
  );

  const isScopedView = activeViewLevel === 'Macro' || Boolean(parentTopologyId);
  const visibleDevices = useMemo(() => {
    if (isUninitializedDefault && !isScopedView) return devices;
    return devices.filter((d) => deviceNodeMetas.has(d.id));
  }, [isUninitializedDefault, isScopedView, devices, deviceNodeMetas]);

  const placedDeviceIds = useMemo(() => new Set(visibleDevices.map((d) => d.id)), [visibleDevices]);

  const unplacedDevices = useMemo(
    () => devices.filter((d) => !placedDeviceIds.has(d.id)),
    [devices, placedDeviceIds],
  );

  const devicesById = useMemo(() => new Map(devices.map((d) => [d.id, d])), [devices]);

  const selectedEncapsulatableIds = useMemo(
    () =>
      nodes
        .filter((n) => n.selected && n.data.kind !== 'Group')
        .map((n) => n.id),
    [nodes],
  );

  const blueprintsByDeviceId = useMemo(() => {
    const bpById = new Map(catalog.map((bp) => [bp.id, bp]));
    const configById = new Map(deviceConfigs.map((c) => [c.id, c]));
    const uniqueByDriver = new Map<string, DeviceBlueprint>();
    const driverCounts = new Map<string, number>();
    for (const bp of catalog) {
      const key = bp.driverType.toLowerCase();
      driverCounts.set(key, (driverCounts.get(key) ?? 0) + 1);
      uniqueByDriver.set(key, bp);
    }

    const map = new Map<string, DeviceBlueprint>();
    for (const device of devices) {
      const cfg = configById.get(device.id);
      if (cfg?.blueprintId && bpById.has(cfg.blueprintId)) {
        map.set(device.id, bpById.get(cfg.blueprintId)!);
        continue;
      }
      const key = (cfg?.driverType ?? device.protocol).toLowerCase();
      if (driverCounts.get(key) === 1 && uniqueByDriver.has(key)) {
        map.set(device.id, uniqueByDriver.get(key)!);
      }
    }
    return map;
  }, [catalog, deviceConfigs, devices]);

  const alarmsByDevice = useMemo(() => {
    const map = new Map<string, Alarm[]>();
    for (const alarm of alarms) {
      const list = map.get(alarm.deviceId) ?? [];
      list.push(alarm);
      map.set(alarm.deviceId, list);
    }
    return map;
  }, [alarms]);

  const handleChangePortFilter = useCallback(
    (deviceId: string, filter: string) => {
      setPortFilterByDevice((prev) => ({ ...prev, [deviceId]: filter }));
      window.requestAnimationFrame(() => updateNodeInternals([deviceId]));
    },
    [updateNodeInternals],
  );

  const connectedHandlesByNode = useMemo(() => {
    const map = new Map<string, Set<string>>();
    const add = (nodeId: string, handleId: string) => {
      let set = map.get(nodeId);
      if (!set) {
        set = new Set<string>();
        map.set(nodeId, set);
      }
      set.add(handleId);
    };

    for (const edge of edgeMetas) {
      const grp = groupFromLevel(edge.level);
      if (edge.sourceBoundaryPortId) {
        add(edge.sourceDeviceId, boundaryOutHandleId(edge.sourceBoundaryPortId));
      } else if (edge.sourcePortIndex !== null && edge.sourcePortIndex !== undefined) {
        add(edge.sourceDeviceId, outputPortHandleId(edge.sourcePortIndex, grp));
        add(edge.sourceDeviceId, outputPortHandleId(edge.sourcePortIndex, 'aux'));
      }
      if (edge.targetBoundaryPortId) {
        add(edge.targetDeviceId, boundaryInHandleId(edge.targetBoundaryPortId));
      } else if (edge.targetPortIndex !== null && edge.targetPortIndex !== undefined) {
        add(edge.targetDeviceId, inputPortHandleId(edge.targetPortIndex, grp));
        add(edge.targetDeviceId, inputPortHandleId(edge.targetPortIndex, 'aux'));
      }
    }
    return map;
  }, [edgeMetas]);

  const allNodePositions: TopologyNodePosition[] = useMemo(() => {
    const devPositions: TopologyNodePosition[] = visibleDevices.map((d, index) => {
      const meta = deviceNodeMetas.get(d.id);
      const pos = savedPositionsRef.current.get(d.id) ?? defaultGridPosition(index);
      return {
        ...meta,
        deviceId: d.id,
        x: pos.x,
        y: pos.y,
        kind: 'Device',
        label: meta?.label || d.name,
      };
    });
    return [...devPositions, ...virtualNodes];
  }, [visibleDevices, deviceNodeMetas, virtualNodes]);

  const allNodePositionsById = useMemo(
    () => new Map(allNodePositions.map((n) => [n.deviceId, n])),
    [allNodePositions],
  );

  const liveImpact = useMemo(
    () => computeFaultImpact(allNodePositions, edgeMetas, visibleDevices, alarms, crosspointsByDevice),
    [allNodePositions, edgeMetas, visibleDevices, alarms, crosspointsByDevice],
  );

  const portsDisplayByDevice = useMemo(() => {
    const map = new Map<
      string,
      {
        inputPorts: InputPortDisplay[];
        outputPorts: OutputPortDisplay[];
        allInputs: InputPortDisplay[];
        allOutputs: OutputPortDisplay[];
        totalPortCount: number;
        videoBankCount: number;
        activePortFilter: string;
      }
    >();
    const liveSignalCtx = {
      edges: edgeMetas,
      crosspointsByDevice,
      devicesById,
      virtualNodesById: new Map(virtualNodes.map((v) => [v.deviceId, v])),
      signalEssencesByDevice,
      resolvedPortLabelsByDevice,
      edgeSignals,
      rootCauseNodeIds: liveImpact.rootCauseNodeIds,
      impactedNodeIds: liveImpact.impactedNodeIds,
      impactedEdgeIds: liveImpact.impactedEdgeIds,
    };

    for (const device of visibleDevices) {
      const raw = buildDevicePorts(
        device,
        portsByDevice,
        crosspointsByDevice,
        talliesByDevice,
        blueprintsByDeviceId.get(device.id),
        routerConfigsByDevice[device.id] ?? null,
        resolvedPortLabelsByDevice?.[device.id],
      );
      const connected = connectedHandlesByNode.get(device.id) ?? new Set<string>();
      const enrichedInputs: InputPortDisplay[] = raw.inputPorts.map((p) => {
        const isConnected = connected.has(p.handleId);
        if (p.group !== 'video' && p.group !== 'monitoring') {
          return { ...p, isConnected };
        }
        const sig = resolveLivePortSignal(
          liveSignalCtx,
          device.id,
          'Input',
          levelFromGroup(p.group),
          p.index,
        );
        return { ...p, isConnected, liveSignalName: sig.signalName, isLostOrImpacted: sig.isLos };
      });
      const enrichedOutputs: OutputPortDisplay[] = raw.outputPorts.map((p) => {
        const isConnected = connected.has(p.handleId);
        if (p.group !== 'video' && p.group !== 'monitoring') {
          return { ...p, isConnected };
        }
        const sig = resolveLivePortSignal(
          liveSignalCtx,
          device.id,
          'Output',
          levelFromGroup(p.group),
          p.index,
        );
        return {
          ...p,
          isConnected,
          liveSignalName: sig.signalName,
          isSignalOrigin: sig.isOrigin,
          isLostOrImpacted: sig.isLos,
        };
      });
      const totalPortCount = enrichedInputs.length + enrichedOutputs.length;
      const maxVideoIdx = Math.max(
        ...enrichedInputs.filter((p) => p.group === 'video').map((p) => p.index),
        ...enrichedOutputs.filter((p) => p.group === 'video').map((p) => p.index),
        -1,
      );
      const videoBankCount = maxVideoIdx >= 0 ? Math.ceil((maxVideoIdx + 1) / BANK_SIZE) : 0;
      const activePortFilter =
        portFilterByDevice[device.id] ??
        (totalPortCount >= LARGE_NODE_PORT_THRESHOLD ? 'bank-0' : 'all');

      const matchesFilter = (port: { index: number; group: PortGroup; handleId: string }) => {
        if (connected.has(port.handleId)) return true;
        if (totalPortCount < LARGE_NODE_PORT_THRESHOLD || activePortFilter === 'all') return true;
        if (activePortFilter === 'connected') return false;
        if (activePortFilter.startsWith('bank-')) {
          if (port.group !== 'video') return true;
          const bankIdx = Number(activePortFilter.slice(5));
          return port.index >= bankIdx * BANK_SIZE && port.index < (bankIdx + 1) * BANK_SIZE;
        }
        return true;
      };

      map.set(device.id, {
        inputPorts: enrichedInputs.filter(matchesFilter),
        outputPorts: enrichedOutputs.filter(matchesFilter),
        allInputs: enrichedInputs,
        allOutputs: enrichedOutputs,
        totalPortCount,
        videoBankCount,
        activePortFilter,
      });
    }
    return map;
  }, [
    visibleDevices,
    devicesById,
    virtualNodes,
    edgeMetas,
    portsByDevice,
    crosspointsByDevice,
    talliesByDevice,
    blueprintsByDeviceId,
    routerConfigsByDevice,
    resolvedPortLabelsByDevice,
    signalEssencesByDevice,
    edgeSignals,
    liveImpact,
    portFilterByDevice,
    connectedHandlesByNode,
  ]);

  const availableHandlesByNode = useMemo(() => {
    const map = new Map<string, Set<string>>();
    for (const device of visibleDevices) {
      const set = new Set<string>([DEV_IN_HANDLE, DEV_OUT_HANDLE]);
      const p = portsDisplayByDevice.get(device.id);
      if (p) {
        for (const ip of p.inputPorts) set.add(ip.handleId);
        for (const op of p.outputPorts) set.add(op.handleId);
      }
      map.set(device.id, set);
    }
    for (const v of virtualNodes) {
      const set = new Set<string>();
      if (v.kind === 'VirtualSource') {
        set.add(DEV_OUT_HANDLE);
      } else if (v.kind === 'VirtualDestination') {
        set.add(DEV_IN_HANDLE);
      } else if (v.kind === 'OffPageConnector') {
        set.add((v.offPageDirection ?? 'Input') === 'Input' ? DEV_OUT_HANDLE : DEV_IN_HANDLE);
      } else if (v.kind === 'Subsystem') {
        set.add(DEV_IN_HANDLE);
        set.add(DEV_OUT_HANDLE);
        for (const bp of v.boundaryPorts ?? []) {
          set.add(bp.direction === 'Input' ? boundaryInHandleId(bp.id) : boundaryOutHandleId(bp.id));
        }
      }
      map.set(v.deviceId, set);
    }
    return map;
  }, [visibleDevices, portsDisplayByDevice, virtualNodes]);

  const handleSignature = useMemo(
    () =>
      [
        ...visibleDevices.map((d) => {
          const p = portsDisplayByDevice.get(d.id);
          return `${d.id}[${p?.activePortFilter ?? 'all'}]:${
            p?.inputPorts.map((x) => x.handleId).join(',') ?? ''
          }|${p?.outputPorts.map((x) => x.handleId).join(',') ?? ''}`;
        }),
        ...virtualNodes
          .filter((v) => v.kind === 'Subsystem')
          .map((v) => `${v.deviceId}:bp:${(v.boundaryPorts ?? []).map((p) => p.id).join(',')}`),
      ].join(';'),
    [visibleDevices, virtualNodes, portsDisplayByDevice],
  );

  useEffect(() => {
    if (!loaded) return;
    const ids = [
      ...visibleDevices.map((d) => d.id),
      ...virtualNodes.filter((v) => v.kind === 'Subsystem').map((v) => v.deviceId),
    ];
    if (ids.length === 0) return;
    const raf = window.requestAnimationFrame(() => updateNodeInternals(ids));
    return () => window.cancelAnimationFrame(raf);
  }, [handleSignature, loaded, visibleDevices, virtualNodes, updateNodeInternals]);

  const applyLayoutData = useCallback((layout: TopologyLayout) => {
    const posMap = new Map<string, { x: number; y: number }>();
    const devMetas = new Map<string, TopologyNodePosition>();
    const nonDevice: TopologyNodePosition[] = [];

    for (const n of layout.nodes) {
      posMap.set(n.deviceId, { x: n.x, y: n.y });
      if ((n.kind ?? 'Device') === 'Device') {
        devMetas.set(n.deviceId, n);
      } else {
        nonDevice.push({ ...n, kind: n.kind ?? 'VirtualSource' });
      }
    }

    savedPositionsRef.current = posMap;
    forceApplySavedPositionsRef.current = true;
    setDeviceNodeMetas(devMetas);
    setVirtualNodes(nonDevice);
    setEdgeMetas(layout.edges.map((e) => ({ ...e, signalType: e.signalType ?? 'Generic' })));
    setActiveTopologyName(layout.name ?? layout.id ?? 'Default');
    setActiveTopologyDescription(layout.description ?? null);
    setParentTopologyId(layout.parentTopologyId ?? null);
    setActiveViewLevel(layout.viewLevel ?? 'Detail');
    const isSavedTimestamp = Boolean(layout.updatedAt && new Date(layout.updatedAt).getFullYear() > 1970);
    setIsUninitializedDefault(
      (layout.id ?? 'default') === 'default' &&
        layout.nodes.length === 0 &&
        layout.edges.length === 0 &&
        !isSavedTimestamp,
    );
    if (isSavedTimestamp) {
      setLastSavedAt(layout.updatedAt!);
    } else {
      setLastSavedAt(null);
    }
    setDirty(false);
    setExternalUpdatePending(false);
  }, []);

  const loadTopologyList = useCallback(async () => {
    try {
      const list = await apiClient.getTopologies();
      setTopologies(list);
    } catch {
      // Keep existing list on transient errors.
    }
  }, []);

  const loadHierarchyReport = useCallback(async (topologyId: string) => {
    try {
      const report = await apiClient.getTopologyHierarchy(topologyId);
      setBreadcrumbs(report.breadcrumbs);
      setHierarchyMismatches(report.boundaryMismatches);
    } catch {
      setBreadcrumbs([]);
      setHierarchyMismatches([]);
    }
  }, []);

  const loadTopology = useCallback(
    async (topologyId: string, parentSubsystemForMaterialize?: TopologyNodePosition | null) => {
      setError(null);
      try {
        const inflight = pendingTopologySaves.get(topologyId);
        if (inflight) {
          await inflight;
        }
        const layout = await apiClient.getTopologyById(topologyId);
        if (parentSubsystemForMaterialize) {
          const mat = materializeMissingOffPageConnectors(parentSubsystemForMaterialize, layout);
          applyLayoutData({ ...layout, nodes: mat.nodes });
          if (mat.addedCount > 0) setDirty(true);
        } else {
          applyLayoutData(layout);
        }
        setActiveTopologyId(topologyId);
        try {
          window.localStorage.setItem('bm_last_topology_id', topologyId);
        } catch {
          // Ignore storage errors.
        }
        setSelectedNodeId(null);
        setSelectedEdgeId(null);
        setTraceTarget(null);
        setLoaded(true);
        void loadHierarchyReport(topologyId);
        void onHydrateLiveState(topologyId);
      } catch (err) {
        if (topologyId !== 'default') {
          try {
            window.localStorage.removeItem('bm_last_topology_id');
          } catch {
            // Ignore storage errors.
          }
          const fallback = await apiClient.getTopologyById('default');
          applyLayoutData(fallback);
          setActiveTopologyId('default');
          setLoaded(true);
          void loadHierarchyReport('default');
          void onHydrateLiveState('default');
          return;
        }
        setError(err instanceof Error ? err.message : String(err));
        setLoaded(true);
      }
    },
    [applyLayoutData, loadHierarchyReport, onHydrateLiveState],
  );

  const buildPersistPayload = useCallback(() => {
    const virtualById = new Map(virtualNodes.map((v) => [v.deviceId, v]));
    const payloadNodes: TopologyNodePosition[] = nodes.map((node) => {
      const virtual = virtualById.get(node.id);
      if (virtual) {
        return {
          ...virtual,
          x: Math.round(node.position.x * 100) / 100,
          y: Math.round(node.position.y * 100) / 100,
        };
      }
      const meta = deviceNodeMetas.get(node.id);
      return {
        ...meta,
        deviceId: node.id,
        x: Math.round(node.position.x * 100) / 100,
        y: Math.round(node.position.y * 100) / 100,
        kind: 'Device',
        label: meta?.label ?? null,
      };
    });

    return {
      name: activeTopologyName,
      description: activeTopologyDescription,
      parentTopologyId,
      viewLevel: activeViewLevel,
      nodes: payloadNodes,
      edges: edgeMetas,
    };
  }, [
    nodes,
    virtualNodes,
    deviceNodeMetas,
    edgeMetas,
    activeTopologyName,
    activeTopologyDescription,
    parentTopologyId,
    activeViewLevel,
  ]);
  const buildPersistPayloadRef = useRef(buildPersistPayload);
  buildPersistPayloadRef.current = buildPersistPayload;

  const persistCurrentSheet = useCallback(async () => {
    const payload = buildPersistPayloadRef.current();
    const saved = await apiClient.saveTopologyById(activeTopologyId, payload, {
      syncParent: Boolean(payload.parentTopologyId),
    });
    applyLayoutData(saved);
    await loadTopologyList();
    await loadHierarchyReport(activeTopologyId);
    return saved;
  }, [activeTopologyId, applyLayoutData, loadTopologyList, loadHierarchyReport]);

  const handleNavigateWithAutoSave = useCallback(
    async (targetTopologyId: string, parentSubsystemForMaterialize?: TopologyNodePosition | null) => {
      if (targetTopologyId === activeTopologyId) return;
      if (dirty && canEdit) {
        try {
          await apiClient.saveTopologyById(activeTopologyId, buildPersistPayloadRef.current(), {
            syncParent: Boolean(parentTopologyId),
          });
          await loadTopologyList();
        } catch (err) {
          setError(err instanceof Error ? err.message : String(err));
          return;
        }
      } else if (dirty && !window.confirm('Discard unsaved layout changes?')) {
        return;
      }
      await loadTopology(targetTopologyId, parentSubsystemForMaterialize);
    },
    [activeTopologyId, dirty, canEdit, parentTopologyId, loadTopologyList, loadTopology],
  );

  const handleNavigateWithAutoSaveRef = useRef(handleNavigateWithAutoSave);
  handleNavigateWithAutoSaveRef.current = handleNavigateWithAutoSave;

  const handleDrillDown = useCallback(
    async (childTopologyId: string, subsystemNodeId?: string) => {
      const subNode = subsystemNodeId
        ? virtualNodes.find((v) => v.deviceId === subsystemNodeId) ??
          deviceNodeMetas.get(subsystemNodeId) ??
          null
        : null;
      await handleNavigateWithAutoSave(childTopologyId, subNode);
    },
    [virtualNodes, deviceNodeMetas, handleNavigateWithAutoSave],
  );
  const handleDrillDownRef = useRef(handleDrillDown);
  handleDrillDownRef.current = handleDrillDown;

  const handleCreateSubdiagramForNode = useCallback(
    async (
      nodeId: string,
      suggestedTitle: string,
      options?: { openAfter?: boolean; skipPrompt?: boolean },
    ) => {
      if (!canEdit) return;
      const childId = generateUniqueSubdiagramSlug(
        suggestedTitle,
        topologies.map((t) => t.id),
      );
      setError(null);
      try {
        await apiClient.saveTopologyById(childId, {
          name: suggestedTitle,
          parentTopologyId: activeTopologyId,
          viewLevel: 'Detail',
          nodes: [],
          edges: [],
        });

        const existingVirtual = virtualNodes.find((v) => v.deviceId === nodeId);
        const existingDeviceMeta = deviceNodeMetas.get(nodeId);
        const updatedSubNode: TopologyNodePosition | null = existingVirtual
          ? { ...existingVirtual, childTopologyId: childId }
          : existingDeviceMeta
            ? { ...existingDeviceMeta, childTopologyId: childId }
            : null;

        setVirtualNodes((prev) =>
          prev.map((v) => (v.deviceId === nodeId ? { ...v, childTopologyId: childId } : v)),
        );
        setDeviceNodeMetas((prev) => {
          if (!prev.has(nodeId)) return prev;
          const next = new Map(prev);
          next.set(nodeId, { ...next.get(nodeId)!, childTopologyId: childId });
          return next;
        });

        if (options?.openAfter) {
          const payload = buildPersistPayloadRef.current();
          const patchedNodes = payload.nodes.map((n) =>
            n.deviceId === nodeId ? { ...n, childTopologyId: childId } : n,
          );
          await apiClient.saveTopologyById(activeTopologyId, { ...payload, nodes: patchedNodes });
          await loadTopologyList();
          await loadTopology(childId, updatedSubNode);
          return;
        }

        await loadTopologyList();
        setDirty(true);
      } catch (err) {
        setError(err instanceof Error ? err.message : String(err));
      }
    },
    [canEdit, topologies, activeTopologyId, virtualNodes, deviceNodeMetas, loadTopologyList, loadTopology],
  );
  const handleCreateSubdiagramRef = useRef(handleCreateSubdiagramForNode);
  handleCreateSubdiagramRef.current = handleCreateSubdiagramForNode;

  const handleRenameNodeInline = useCallback((nodeId: string, nextLabel: string) => {
    setVirtualNodes((prev) =>
      prev.map((v) =>
        v.deviceId === nodeId
          ? {
              ...v,
              label: nextLabel,
              ...(v.kind === 'OffPageConnector' ? { offPageTargetLabel: nextLabel } : {}),
            }
          : v,
      ),
    );
    setDeviceNodeMetas((prev) => {
      if (!prev.has(nodeId)) return prev;
      const next = new Map(prev);
      next.set(nodeId, { ...next.get(nodeId)!, label: nextLabel });
      return next;
    });
    setDirty(true);
  }, []);

  const getRoomSpatialRects = useCallback((): SpatialRect[] => {
    const rooms: SpatialRect[] = [];
    for (const n of nodes) {
      if (n.data.kind !== 'Group') continue;
      rooms.push({
        id: n.id,
        x: n.position.x,
        y: n.position.y,
        width: n.data.roomWidth ?? 460,
        height: n.data.roomHeight ?? 320,
      });
    }
    return rooms;
  }, [nodes]);

  const getSubsystemSpatialRects = useCallback((): SpatialRect[] => {
    const subs: SpatialRect[] = [];
    for (const n of nodes) {
      if (n.data.kind !== 'Subsystem') continue;
      const size = estimateNodeSize(
        'Subsystem',
        [],
        [],
        0,
        n.data.boundaryPorts?.length ?? 0,
      );
      subs.push({
        id: n.id,
        x: n.position.x,
        y: n.position.y,
        width: n.measured?.width ?? size.width,
        height: n.measured?.height ?? size.height,
      });
    }
    return subs;
  }, [nodes]);

  const handleFitRoom = useCallback(
    (roomId: string) => {
      const nodeSizes = new Map<string, { width: number; height: number }>();
      const positions = new Map<string, { x: number; y: number }>();
      for (const n of nodes) {
        positions.set(n.id, n.position);
        const size = estimateNodeSize(
          n.data.kind,
          n.data.inputPorts,
          n.data.outputPorts,
          n.data.totalPortCount,
          n.data.boundaryPorts?.length ?? 0,
          n.data.roomWidth,
          n.data.roomHeight,
        );
        nodeSizes.set(n.id, {
          width: n.measured?.width ?? size.width,
          height: n.measured?.height ?? size.height,
        });
      }
      const layoutInputs = nodes.map((n) => {
        const meta = deviceNodeMetas.get(n.id) ?? virtualNodes.find((v) => v.deviceId === n.id);
        return {
          ...meta,
          deviceId: n.id,
          x: n.position.x,
          y: n.position.y,
          kind: n.data.kind,
          label: n.data.name,
        };
      });
      const bounds = computeRoomContainerBounds(layoutInputs, positions, nodeSizes);
      const rb = bounds.get(roomId);
      if (!rb) return;
      setVirtualNodes((prev) =>
        prev.map((v) => (v.deviceId === roomId ? { ...v, x: rb.x, y: rb.y, width: rb.width, height: rb.height } : v)),
      );
      setNodes((curr) =>
        curr.map((n) =>
          n.id === roomId
            ? { ...n, position: { x: rb.x, y: rb.y }, data: { ...n.data, roomWidth: rb.width, roomHeight: rb.height } }
            : n,
        ),
      );
      setDirty(true);
    },
    [nodes, deviceNodeMetas, virtualNodes, setNodes],
  );
  const handleFitRoomRef = useRef(handleFitRoom);
  handleFitRoomRef.current = handleFitRoom;

  // Add a dynamic boundary pin directly onto a Subsystem AND materialize its OffPageConnector in the child sheet.
  const handleAddBoundaryPin = useCallback(
    async (
      subsystemNodeId: string,
      direction: 'Input' | 'Output',
      preferredSignalType: SignalType = 'Sdi',
      preferredLabel?: string,
    ): Promise<BoundaryPortRef | null> => {
      if (!canEdit) return null;
      const subNode = virtualNodes.find((v) => v.deviceId === subsystemNodeId);
      if (!subNode || subNode.kind !== 'Subsystem') return null;

      let childId = subNode.childTopologyId ?? null;
      if (!childId) {
        childId = generateUniqueSubdiagramSlug(subNode.label || subsystemNodeId, topologies.map((t) => t.id));
        await apiClient.saveTopologyById(childId, {
          name: subNode.label || subsystemNodeId,
          parentTopologyId: activeTopologyId,
          viewLevel: 'Detail',
          nodes: [],
          edges: [],
        });
      }

      const existingPins = subNode.boundaryPorts ?? [];
      const countDir = existingPins.filter((p) => p.direction === direction).length + 1;
      const bpId = `bp-${direction === 'Input' ? 'in' : 'out'}-${Date.now().toString(36)}`;
      const opId = `op-${bpId}`;
      const label = preferredLabel || `${direction === 'Input' ? 'IN' : 'OUT'} ${countDir}`;
      const newPin: BoundaryPortRef = {
        id: bpId,
        label,
        direction,
        signalType: preferredSignalType,
        offPageNodeId: opId,
        targetLabel: direction === 'Input' ? `DE ${activeTopologyName}` : `A ${activeTopologyName}`,
      };

      try {
        const child = await apiClient.getTopologyById(childId);
        const existingOps = child.nodes.filter(
          (n) => n.kind === 'OffPageConnector' && (n.offPageDirection ?? 'Input') === direction,
        );
        const nextY = existingOps.reduce((max, n) => Math.max(max, n.y + 84), 90);
        const maxX = child.nodes
          .filter((n) => n.kind !== 'OffPageConnector' && n.kind !== 'Group')
          .reduce((max, n) => Math.max(max, n.x + 360), 620);

        const nextChildNodes: TopologyNodePosition[] = [
          ...child.nodes,
          {
            deviceId: opId,
            x: direction === 'Input' ? 40 : Math.round(maxX + 120),
            y: nextY,
            kind: 'OffPageConnector',
            label,
            offPageDirection: direction,
            offPageTargetLabel: newPin.targetLabel,
            linkedBoundaryPortId: bpId,
            linkedTopologyId: activeTopologyId,
            signalType: preferredSignalType,
          },
        ];

        await apiClient.saveTopologyById(childId, {
          name: child.name,
          description: child.description,
          parentTopologyId: child.parentTopologyId ?? activeTopologyId,
          viewLevel: child.viewLevel ?? 'Detail',
          nodes: nextChildNodes,
          edges: child.edges,
        });

        setVirtualNodes((prev) =>
          prev.map((v) =>
            v.deviceId === subsystemNodeId
              ? { ...v, childTopologyId: childId, boundaryPorts: [...(v.boundaryPorts ?? []), newPin] }
              : v,
          ),
        );
        await loadTopologyList();
        setDirty(true);
        showToast(`Puerto ${direction === 'Input' ? 'IN' : 'OUT'} "${label}" añadido al bloque.`, childId);
        return newPin;
      } catch (err) {
        setError(err instanceof Error ? err.message : String(err));
        return null;
      }
    },
    [canEdit, virtualNodes, topologies, activeTopologyId, activeTopologyName, loadTopologyList, showToast],
  );
  const handleAddBoundaryPinRef = useRef(handleAddBoundaryPin);
  handleAddBoundaryPinRef.current = handleAddBoundaryPin;

  const placePrimitiveAt = useCallback(
    async (
      payload: Extract<CadDragPayload, { source: 'primitive' }>,
      flowX: number,
      flowY: number,
    ) => {
      if (!canEdit) return;
      const prefix =
        payload.kind === 'VirtualSource'
          ? 'src'
          : payload.kind === 'VirtualDestination'
            ? 'dst'
            : payload.kind === 'Subsystem'
              ? 'sub'
              : payload.kind === 'OffPageConnector'
                ? 'op'
                : 'room';
      const id = `${prefix}-${Date.now().toString(36)}`;
      const roomId = payload.kind === 'Group' ? null : findContainingRoom({ x: flowX, y: flowY }, getRoomSpatialRects());

      let autoChildId: string | undefined;
      if (payload.kind === 'Subsystem') {
        autoChildId = generateUniqueSubdiagramSlug(
          payload.label,
          topologies.map((t) => t.id),
        );
        try {
          await apiClient.saveTopologyById(autoChildId, {
            name: payload.label,
            parentTopologyId: activeTopologyId,
            viewLevel: 'Detail',
            nodes: [],
            edges: [],
          });
          await loadTopologyList();
        } catch (err) {
          setError(err instanceof Error ? err.message : String(err));
          return;
        }
      }

      const x = Math.round(flowX);
      const y = Math.round(flowY);
      savedPositionsRef.current.set(id, { x, y });
      setVirtualNodes((prev) => [
        ...prev,
        {
          deviceId: id,
          x,
          y,
          kind: payload.kind,
          label: payload.label,
          groupId: roomId,
          ...(payload.kind === 'Group' ? { width: 520, height: 340 } : {}),
          ...(payload.kind === 'OffPageConnector'
            ? {
                offPageDirection: payload.direction ?? 'Input',
                offPageTargetLabel: payload.label,
                linkedBoundaryPortId: `bp-${id}`,
                linkedTopologyId: parentTopologyId ?? undefined,
                signalType: 'Sdi',
              }
            : {}),
          ...(payload.kind === 'Subsystem' ? { childTopologyId: autoChildId, boundaryPorts: [] } : {}),
        },
      ]);
      setSelectedNodeId(id);
      setSelectedEdgeId(null);
      setDirty(true);
      if (payload.kind === 'Subsystem' && autoChildId) {
        showToast(`Bloque "${payload.label}" creado.`, autoChildId);
      }
    },
    [canEdit, topologies, activeTopologyId, parentTopologyId, getRoomSpatialRects, loadTopologyList, showToast],
  );

  const placeDeviceAt = useCallback(
    (deviceId: string, flowX: number, flowY: number) => {
      if (!canEdit || !deviceId) return;
      const dev = devicesById.get(deviceId);
      if (!dev) return;
      const x = Math.round(flowX);
      const y = Math.round(flowY);
      const roomId = findContainingRoom({ x: x + 150, y: y + 60 }, getRoomSpatialRects());
      savedPositionsRef.current.set(deviceId, { x, y });
      setDeviceNodeMetas((prev) => {
        const next = new Map(prev);
        next.set(deviceId, { deviceId, x, y, kind: 'Device', label: dev.name, groupId: roomId });
        return next;
      });
      setSelectedNodeId(deviceId);
      setSelectedEdgeId(null);
      setDirty(true);
    },
    [canEdit, devicesById, getRoomSpatialRects],
  );

  const getCanvasCenterFlowCoords = useCallback(() => {
    const rect = canvasWrapRef.current?.getBoundingClientRect();
    if (!rect) return { x: 180, y: 120 };
    return screenToFlowPosition({ x: rect.left + rect.width / 2, y: rect.top + rect.height / 2 });
  }, [screenToFlowPosition]);

  const handleCreateSheetFromSidebar = useCallback(
    async (name: string, viewLevel: TopologyViewLevel, parentId: string | null) => {
      if (!canEdit) return;
      const id = generateUniqueSubdiagramSlug(name, topologies.map((t) => t.id));
      setError(null);
      try {
        await apiClient.saveTopologyById(id, {
          name,
          viewLevel,
          parentTopologyId: parentId,
          nodes: [],
          edges: [],
        });
        await loadTopologyList();
        await handleNavigateWithAutoSave(id);
      } catch (err) {
        setError(err instanceof Error ? err.message : String(err));
      }
    },
    [canEdit, topologies, loadTopologyList, handleNavigateWithAutoSave],
  );

  const handleEncapsulateSelection = useCallback(
    async (blockLabel: string) => {
      if (!canEdit || selectedEncapsulatableIds.length < 2) return;
      const trimmed = blockLabel.trim() || 'NUEVO BLOQUE';
      const childId = generateUniqueSubdiagramSlug(trimmed, topologies.map((t) => t.id));
      const parentLayout: TopologyLayout = {
        id: activeTopologyId,
        name: activeTopologyName,
        description: activeTopologyDescription,
        parentTopologyId,
        viewLevel: activeViewLevel,
        nodes: buildPersistPayloadRef.current().nodes,
        edges: edgeMetas,
        updatedAt: new Date().toISOString(),
      };

      const res = encapsulateSelectionIntoSubsystem(parentLayout, selectedEncapsulatableIds, {
        label: trimmed,
        childTopologyId: childId,
      });

      try {
        await apiClient.saveTopologyById(childId, {
          name: res.childLayout.name,
          parentTopologyId: activeTopologyId,
          viewLevel: 'Detail',
          nodes: res.childLayout.nodes,
          edges: res.childLayout.edges,
        });
        const savedParent = await apiClient.saveTopologyById(activeTopologyId, {
          name: res.parentLayout.name,
          description: res.parentLayout.description,
          parentTopologyId: res.parentLayout.parentTopologyId,
          viewLevel: res.parentLayout.viewLevel,
          nodes: res.parentLayout.nodes,
          edges: res.parentLayout.edges,
        });
        applyLayoutData(savedParent);
        await loadTopologyList();
        await loadHierarchyReport(activeTopologyId);
        setEncapsulateModalOpen(false);
        setEncapsulateDraftName('');
        showToast(
          `Encapsulados ${selectedEncapsulatableIds.length} nodos en "${trimmed}" (${res.createdPins} puertos).`,
          childId,
        );
      } catch (err) {
        setError(err instanceof Error ? err.message : String(err));
      }
    },
    [
      canEdit,
      selectedEncapsulatableIds,
      topologies,
      activeTopologyId,
      activeTopologyName,
      activeTopologyDescription,
      parentTopologyId,
      activeViewLevel,
      edgeMetas,
      applyLayoutData,
      loadTopologyList,
      loadHierarchyReport,
      showToast,
    ],
  );

  const dirtyRef = useRef(dirty);
  dirtyRef.current = dirty;
  const loadedRef = useRef(loaded);
  loadedRef.current = loaded;
  const canEditRef = useRef(canEdit);
  canEditRef.current = canEdit;
  const savingRef = useRef(saving);
  savingRef.current = saving;
  const activeTopologyIdRef = useRef(activeTopologyId);
  activeTopologyIdRef.current = activeTopologyId;
  const parentTopologyIdRef = useRef(parentTopologyId);
  parentTopologyIdRef.current = parentTopologyId;

  // Flush unsaved edits immediately on tab switch (unmount) or browser pagehide.
  const flushDirtyKeepalive = useCallback(() => {
    if (!loadedRef.current || !canEditRef.current || !dirtyRef.current || savingRef.current) {
      return;
    }
    const id = activeTopologyIdRef.current;
    const payload = buildPersistPayloadRef.current();
    const query = parentTopologyIdRef.current ? '?syncParent=true' : '';
    const token = getAuthToken();
    const headers: Record<string, string> = { 'Content-Type': 'application/json' };
    if (token) headers.Authorization = `Bearer ${token}`;
    dirtyRef.current = false;
    try {
      const savePromise = fetch(`${API_BASE}/api/topologies/${encodeURIComponent(id)}${query}`, {
        method: 'PUT',
        headers,
        body: JSON.stringify(payload),
        keepalive: true,
      })
        .then(() => undefined)
        .catch(() => undefined)
        .finally(() => {
          if (pendingTopologySaves.get(id) === savePromise) {
            pendingTopologySaves.delete(id);
          }
        });
      pendingTopologySaves.set(id, savePromise);
    } catch {
      // Best-effort flush on teardown.
    }
  }, []);

  useEffect(() => {
    window.addEventListener('pagehide', flushDirtyKeepalive);
    return () => {
      window.removeEventListener('pagehide', flushDirtyKeepalive);
      flushDirtyKeepalive();
    };
  }, [flushDirtyKeepalive]);

  // Continuous debounced auto-save (700ms) while editing Signal Flow.
  useEffect(() => {
    if (!loaded || !canEdit) return;
    if (!dirty) {
      setAutoSaveStatus((prev) => (prev === 'saving' ? prev : 'saved'));
      return;
    }
    if (isDraggingNode || saving) {
      setAutoSaveStatus('pending');
      return;
    }

    setAutoSaveStatus('pending');
    const timer = window.setTimeout(() => {
      void (async () => {
        setAutoSaveStatus('saving');
        const targetId = activeTopologyIdRef.current;
        const payload = buildPersistPayloadRef.current();
        try {
          const saved = await apiClient.saveTopologyById(targetId, payload, {
            syncParent: Boolean(payload.parentTopologyId),
          });
          if (activeTopologyIdRef.current === targetId) {
            if (saved.updatedAt && new Date(saved.updatedAt).getFullYear() > 1970) {
              setLastSavedAt(saved.updatedAt);
            }
            setDirty(false);
            setAutoSaveStatus('saved');
            void loadTopologyList();
            void loadHierarchyReport(targetId);
          }
        } catch {
          if (activeTopologyIdRef.current === targetId) {
            setAutoSaveStatus('error');
          }
        }
      })();
    }, 700);

    return () => window.clearTimeout(timer);
  }, [loaded, canEdit, dirty, isDraggingNode, saving, dragSaveSeq, edgeMetas, virtualNodes, deviceNodeMetas, activeViewLevel, activeTopologyName, activeTopologyDescription, parentTopologyId, loadTopologyList, loadHierarchyReport]);

  useEffect(() => {
    void loadTopologyList();
    let initialId = 'default';
    try {
      const remembered = window.localStorage.getItem('bm_last_topology_id');
      if (remembered && remembered.trim()) initialId = remembered.trim();
    } catch {
      // Ignore storage errors.
    }
    void loadTopology(initialId);
    void onHydrateLiveState();
    void apiClient.getCatalog().then(setCatalog).catch(() => {});
    void apiClient.getDeviceConfigs().then(setDeviceConfigs).catch(() => {});
  }, [loadTopologyList, loadTopology, onHydrateLiveState]);

  useEffect(() => {
    void apiClient.getDeviceConfigs().then(setDeviceConfigs).catch(() => {});
  }, [devices.length, signalEssenceSeq]);

  useEffect(() => {
    if (topologyUpdateSeq === lastSeqRef.current) return;
    lastSeqRef.current = topologyUpdateSeq;
    void loadTopologyList();
    if (!dirty) {
      void loadTopology(activeTopologyId);
    } else {
      setExternalUpdatePending(true);
    }
  }, [topologyUpdateSeq, dirty, activeTopologyId, loadTopology, loadTopologyList]);

  // CAD Keyboard Shortcuts
  useEffect(() => {
    if (kioskMode) return;
    const onKeyDown = (e: KeyboardEvent) => {
      const target = e.target as HTMLElement | null;
      const inInput =
        target &&
        (target.tagName === 'INPUT' ||
          target.tagName === 'TEXTAREA' ||
          target.tagName === 'SELECT' ||
          target.isContentEditable);
      if (inInput) return;

      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'g') {
        if (canEdit && selectedEncapsulatableIds.length >= 2) {
          e.preventDefault();
          setEncapsulateDraftName('');
          setEncapsulateModalOpen(true);
        }
        return;
      }

      if (e.ctrlKey || e.metaKey || e.altKey) return;

      const k = e.key.toLowerCase();
      if (k === 'a' && canEdit) {
        e.preventDefault();
        const rect = canvasWrapRef.current?.getBoundingClientRect();
        const sx = rect ? rect.left + rect.width / 2 : 400;
        const sy = rect ? rect.top + rect.height / 2 : 300;
        const flow = screenToFlowPosition({ x: sx, y: sy });
        setQuickAddMenu({ screenX: sx, screenY: sy, flowX: flow.x, flowY: flow.y });
      } else if (k === 'f') {
        e.preventDefault();
        void fitView({ duration: 250 });
      } else if (k === 'b') {
        e.preventDefault();
        setBusMode((prev) => !prev);
      } else if (k === 'escape') {
        setQuickAddMenu(null);
        setContextMenu(null);
        setEncapsulateModalOpen(false);
        setTraceTarget(null);
      }
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [kioskMode, canEdit, selectedEncapsulatableIds.length, screenToFlowPosition, fitView]);

  const nodeLabelsById = useMemo(() => {
    const map = new Map<string, string>();
    for (const d of devices) {
      const meta = deviceNodeMetas.get(d.id);
      map.set(d.id, meta?.label || d.name);
    }
    for (const v of virtualNodes) {
      map.set(v.deviceId, v.label || v.deviceId);
    }
    return map;
  }, [devices, deviceNodeMetas, virtualNodes]);

  const roomOptions = useMemo(
    () =>
      virtualNodes
        .filter((n) => n.kind === 'Group')
        .map((n) => ({ id: n.deviceId, label: n.label || n.deviceId })),
    [virtualNodes],
  );

  const faultImpact = useMemo(() => {
    if (!showImpact) {
      return {
        rootCauseNodeIds: new Set<string>(),
        impactedNodeIds: new Set<string>(),
        impactedEdgeIds: new Set<string>(),
      };
    }
    return liveImpact;
  }, [showImpact, liveImpact]);

  const activeTrace = useMemo(() => {
    if (!traceTarget) return null;
    return traceSignalPath(edgeMetas, crosspointsByDevice, portsByDevice, traceTarget);
  }, [traceTarget, edgeMetas, crosspointsByDevice, portsByDevice]);

  // Sync React Flow nodes
  useEffect(() => {
    if (!loaded) return;

    setNodes((currentNodes) => {
      const useSaved = forceApplySavedPositionsRef.current;
      forceApplySavedPositionsRef.current = false;
      const currentPosMap = new Map<string, { x: number; y: number }>();
      const currentSelectedMap = new Map<string, boolean>();
      for (const node of currentNodes) {
        if (!useSaved) {
          currentPosMap.set(node.id, node.position);
        }
        currentSelectedMap.set(node.id, Boolean(node.selected));
      }

      const deviceNodes: AnyFlowNode[] = visibleDevices.map((device, index) => {
        const meta = deviceNodeMetas.get(device.id);
        const position =
          currentPosMap.get(device.id) ??
          savedPositionsRef.current.get(device.id) ??
          defaultGridPosition(index);

        const healthInfo = computeHealth(device, alarmsByDevice.get(device.id) ?? []);
        const xpts = crosspointsByDevice[device.id] ?? [];
        const lockedCount = xpts.filter((c) => c.isLocked).length;
        const tallies = talliesByDevice[device.id] ?? [];
        const tallyStates = tallies.flatMap((t) =>
          [t.leftTally, t.rightTally].filter((s) => s && s !== 'Off'),
        );
        const kpis = extractTopKpis(parametersByDevice[device.id] ?? []);
        const ports = portsDisplayByDevice.get(device.id) ?? {
          inputPorts: [],
          outputPorts: [],
          allInputs: [],
          allOutputs: [],
          totalPortCount: 0,
          videoBankCount: 0,
          activePortFilter: 'all',
        };
        const vhConfig = routerConfigsByDevice[device.id];
        const bp = blueprintsByDeviceId.get(device.id);
        const { brand, model } = deriveBrandAndModel(
          device.name,
          bp?.name,
          vhConfig?.modelName,
          meta?.brand,
          meta?.model,
        );

        const isTraced = activeTrace ? activeTrace.nodeIds.has(device.id) : false;
        const isDimmed = activeTrace ? !isTraced : false;

        return {
          id: device.id,
          type: 'device',
          position,
          selected: currentSelectedMap.get(device.id) ?? false,
          data: {
            deviceId: device.id,
            kind: 'Device',
            name: meta?.label || device.name,
            protocol: device.protocol,
            endpoint: device.endpoint,
            connectionState: device.connectionState,
            ...healthInfo,
            isRootCause: faultImpact.rootCauseNodeIds.has(device.id),
            isImpacted: faultImpact.impactedNodeIds.has(device.id),
            isTraced,
            isDimmed,
            activeRoutesCount: xpts.length,
            lockedRoutesCount: lockedCount,
            takeMode: vhConfig?.takeMode,
            tallyStates,
            kpis,
            totalPortCount: ports.totalPortCount,
            videoBankCount: ports.videoBankCount,
            activePortFilter: ports.activePortFilter,
            inputPorts: ports.inputPorts,
            outputPorts: ports.outputPorts,
            rackLocation: meta?.rackLocation ?? null,
            patchPanelRef: meta?.patchPanelRef ?? null,
            brand,
            model,
            childTopologyId: meta?.childTopologyId ?? null,
            onDrillDown: (childId, nodeId) => void handleDrillDownRef.current(childId, nodeId),
            onPortClick: handlePortClick,
            onPortHoverStart: kioskMode ? undefined : portHover.onPortHoverStart,
            onPortHoverEnd: kioskMode ? undefined : portHover.onPortHoverEnd,
            onChangePortFilter: handleChangePortFilter,
            onPortContextMenu: kioskMode
              ? undefined
              : (e, info) => {
                  const level = levelFromGroup(info.group);
                  setContextMenu({
                    x: e.clientX,
                    y: e.clientY,
                    target: {
                      kind: 'port',
                      deviceId: device.id,
                      deviceName: device.name,
                      portIndex: info.portIndex,
                      portLabel: info.portLabel,
                      direction: info.direction,
                      level,
                      portLabelMode: info.portLabelMode,
                      isLocked: info.isLocked,
                      lockOwnership: info.lockOwnership,
                      canConfigureLabels:
                        Boolean(onQuickConfigurePortLabel) ||
                        (Boolean(onQuickSetPortLabel) &&
                          device.capabilities.includes('RouterConfigurationControl')),
                      canLockOutputs:
                        Boolean(onQuickToggleLock) &&
                        device.capabilities.includes('RouterLockControl'),
                    },
                  });
                },
          },
        };
      });

      const extraNodes: AnyFlowNode[] = virtualNodes.map((v, idx) => {
        const position =
          currentPosMap.get(v.deviceId) ??
          savedPositionsRef.current.get(v.deviceId) ??
          defaultGridPosition(visibleDevices.length + idx);

        const kind = v.kind ?? 'VirtualSource';
        const isTraced = activeTrace ? activeTrace.nodeIds.has(v.deviceId) : false;
        const isDimmed = activeTrace ? kind !== 'Group' && !isTraced : false;
        let offPageSignalName: string | null = null;
        if (kind === 'OffPageConnector') {
          const matchingEdge = edgeMetas.find(
            (e) => e.sourceDeviceId === v.deviceId || e.targetDeviceId === v.deviceId,
          );
          offPageSignalName = matchingEdge
            ? (edgeSignals[matchingEdge.id]?.signalName ?? null)
            : null;
        }

        return {
          id: v.deviceId,
          type: resolveNodeType(kind),
          position,
          selected: currentSelectedMap.get(v.deviceId) ?? false,
          zIndex: kind === 'Group' ? -1 : undefined,
          data: {
            deviceId: v.deviceId,
            kind,
            name: v.label || v.deviceId,
            subtitle: v.subtitle,
            health: 'connected',
            activeAlarms: 0,
            criticalAlarms: 0,
            warningAlarms: 0,
            isRootCause: false,
            isImpacted: faultImpact.impactedNodeIds.has(v.deviceId),
            isTraced,
            isDimmed,
            activeRoutesCount: 0,
            lockedRoutesCount: 0,
            tallyStates: [],
            kpis: [],
            totalPortCount: 0,
            videoBankCount: 0,
            activePortFilter: 'all',
            inputPorts: [],
            outputPorts: [],
            childTopologyId: v.childTopologyId ?? null,
            boundaryPorts: v.boundaryPorts ?? [],
            offPageDirection: v.offPageDirection ?? null,
            offPageTargetLabel: v.offPageTargetLabel ?? null,
            offPageSignalName,
            linkedTopologyId: v.linkedTopologyId ?? parentTopologyId ?? null,
            signalType: v.signalType ?? null,
            roomWidth: v.width ?? 460,
            roomHeight: v.height ?? 320,
            isDropTarget:
              (kind === 'Subsystem' && dropTargetSubsystemId === v.deviceId) ||
              (kind === 'Group' && dropTargetRoomId === v.deviceId),
            onDrillDown: (childId, nodeId) => void handleDrillDownRef.current(childId, nodeId),
            onCreateAndOpenSubdiagram:
              canEdit && kind === 'Subsystem'
                ? (nodeId, label) => {
                    void handleCreateSubdiagramRef.current(nodeId, label, {
                      openAfter: true,
                      skipPrompt: true,
                    });
                  }
                : undefined,
            onJumpToTopology: (topoId) => void handleNavigateWithAutoSaveRef.current(topoId),
            onRenameNode: canEdit ? handleRenameNodeInline : undefined,
            onAddBoundaryPin:
              canEdit && kind === 'Subsystem'
                ? (subId, dir) => {
                    void handleAddBoundaryPinRef.current(subId, dir);
                  }
                : undefined,
            onFitRoom:
              canEdit && kind === 'Group'
                ? (roomId) => handleFitRoomRef.current(roomId)
                : undefined,
          },
        };
      });

      return [
        ...extraNodes.filter((n) => n.data.kind === 'Group'),
        ...deviceNodes,
        ...extraNodes.filter((n) => n.data.kind !== 'Group'),
      ];
    });
  }, [
    loaded,
    visibleDevices,
    deviceNodeMetas,
    virtualNodes,
    alarmsByDevice,
    crosspointsByDevice,
    talliesByDevice,
    parametersByDevice,
    routerConfigsByDevice,
    blueprintsByDeviceId,
    portsDisplayByDevice,
    faultImpact,
    activeTrace,
    parentTopologyId,
    dropTargetSubsystemId,
    dropTargetRoomId,
    edgeMetas,
    edgeSignals,
    canEdit,
    handleRenameNodeInline,
    handlePortClick,
    handleChangePortFilter,
    setNodes,
  ]);

  useEffect(() => {
    if (!loaded) return;
    let cancelled = false;
    void apiClient
      .getTopologySignals(activeTopologyId)
      .then((map) => {
        if (!cancelled) setEdgeSignals(map);
      })
      .catch(() => {});
    return () => {
      cancelled = true;
    };
  }, [loaded, activeTopologyId, signalEssenceSeq, crosspointsByDevice, alarms]);

  const busLayoutMetaMap = useMemo(() => {
    const nodeRects = new Map<string, NodeRect>();
    for (const n of nodes) {
      const size = estimateNodeSize(
        n.data.kind,
        n.data.inputPorts,
        n.data.outputPorts,
        n.data.totalPortCount,
        n.data.boundaryPorts?.length ?? 0,
        n.data.roomWidth,
        n.data.roomHeight,
      );
      const meta = deviceNodeMetas.get(n.id) ?? virtualNodes.find((v) => v.deviceId === n.id);
      nodeRects.set(n.id, {
        id: n.id,
        x: n.position.x,
        y: n.position.y,
        width: n.measured?.width ?? size.width,
        height: n.measured?.height ?? size.height,
        groupId: meta?.groupId ?? null,
      });
    }

    return computeBusLayoutMeta(edgeMetas, nodeRects, {
      busEnabled: busMode && activeViewLevel !== 'Macro',
      laneSpacing: 16,
    });
  }, [nodes, edgeMetas, deviceNodeMetas, virtualNodes, busMode, activeViewLevel]);

  useEffect(() => {
    setEdges(
      edgeMetas.map((meta, idx) => {
        const isTraced = activeTrace ? activeTrace.edgeIds.has(meta.id) : false;
        const isDimmed = activeTrace ? !isTraced : false;
        const isImpacted = faultImpact.impactedEdgeIds.has(meta.id);
        const essence = edgeSignals[meta.id] ?? null;
        const isLos = essence?.presence === 'LossOfSignal';
        const sigStyle = getSignalTypeStyle(meta.signalType);
        const stroke = isImpacted || isLos ? '#ff5f56' : isTraced ? '#ffffff' : sigStyle.stroke;

        const srcHandles = availableHandlesByNode.get(meta.sourceDeviceId);
        const dstHandles = availableHandlesByNode.get(meta.targetDeviceId);
        const edgeGroup = groupFromLevel(meta.level);
        const desiredSrc = meta.sourceBoundaryPortId
          ? boundaryOutHandleId(meta.sourceBoundaryPortId)
          : meta.sourcePortIndex !== null && meta.sourcePortIndex !== undefined
            ? outputPortHandleId(meta.sourcePortIndex, edgeGroup)
            : DEV_OUT_HANDLE;
        const desiredDst = meta.targetBoundaryPortId
          ? boundaryInHandleId(meta.targetBoundaryPortId)
          : meta.targetPortIndex !== null && meta.targetPortIndex !== undefined
            ? inputPortHandleId(meta.targetPortIndex, edgeGroup)
            : DEV_IN_HANDLE;

        const sourceHandle = srcHandles?.has(desiredSrc) ? desiredSrc : DEV_OUT_HANDLE;
        const targetHandle = dstHandles?.has(desiredDst) ? desiredDst : DEV_IN_HANDLE;
        const macroSummary =
          activeViewLevel === 'Macro'
            ? computeMacroEdgeSummary(meta, allNodePositionsById, edgeMetas)
            : meta.aggregatedSummary ?? null;

        return {
          id: meta.id,
          source: meta.sourceDeviceId,
          target: meta.targetDeviceId,
          sourceHandle,
          targetHandle,
          type: 'broadcastWire',
          markerEnd: { type: MarkerType.ArrowClosed, color: stroke, width: 14, height: 14 },
          data: {
            signalType: meta.signalType ?? 'Generic',
            wireLabel: resolveWireLabel(meta, idx),
            label: meta.label ?? null,
            aggregatedSummary: macroSummary,
            isMacroEdge: activeViewLevel === 'Macro',
            isImpacted,
            isTraced,
            isDimmed,
            presence: essence?.presence ?? null,
            busMeta: busLayoutMetaMap.get(meta.id) ?? null,
            stroke,
            strokeWidth: isTraced ? 3.2 : isImpacted || isLos ? 2.6 : sigStyle.strokeWidth,
            busStrokeWidth: sigStyle.busStrokeWidth,
            strokeDasharray: isTraced ? undefined : sigStyle.strokeDasharray,
          },
        };
      }),
    );
  }, [
    edgeMetas,
    availableHandlesByNode,
    faultImpact,
    activeTrace,
    edgeSignals,
    busLayoutMetaMap,
    activeViewLevel,
    allNodePositionsById,
    setEdges,
  ]);

  const handleSave = async () => {
    if (!canEdit) return;
    setSaving(true);
    setError(null);
    try {
      await persistCurrentSheet();
      void onHydrateLiveState(activeTopologyId);
      showToast(parentTopologyId ? 'Hoja guardada y pines sincronizados con el padre.' : 'Plano guardado.');
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setSaving(false);
    }
  };

  const handleSyncBoundaries = async () => {
    if (!canEdit) return;
    setError(null);
    try {
      let currentLayout: TopologyLayout = {
        id: activeTopologyId,
        name: activeTopologyName,
        description: activeTopologyDescription,
        parentTopologyId,
        viewLevel: activeViewLevel,
        nodes: buildPersistPayloadRef.current().nodes,
        edges: edgeMetas,
        updatedAt: new Date().toISOString(),
      };
      let changed = false;
      for (const node of currentLayout.nodes) {
        if (node.kind !== 'Subsystem' || !node.childTopologyId) continue;
        try {
          const child = await apiClient.getTopologyById(node.childTopologyId);
          currentLayout = syncSubsystemBoundaries(currentLayout, node.deviceId, child);
          changed = true;
        } catch {
          // Skip missing child
        }
      }
      if (changed) {
        const saved = await apiClient.saveTopologyById(activeTopologyId, {
          name: currentLayout.name,
          description: currentLayout.description,
          parentTopologyId: currentLayout.parentTopologyId,
          viewLevel: currentLayout.viewLevel,
          nodes: currentLayout.nodes,
          edges: currentLayout.edges,
        });
        applyLayoutData(saved);
        await loadHierarchyReport(activeTopologyId);
        showToast('Fronteras sincronizadas.');
      }
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    }
  };

  const handleRenameSheet = async (targetId: string, newName: string) => {
    const trimmed = newName.trim();
    if (!canEdit || !trimmed) return;
    setError(null);
    try {
      if (targetId === activeTopologyId) {
        const payload = buildPersistPayloadRef.current();
        const saved = await apiClient.saveTopologyById(
          activeTopologyId,
          { ...payload, name: trimmed },
          { syncParent: Boolean(payload.parentTopologyId) },
        );
        applyLayoutData(saved);
        await loadTopologyList();
        await loadHierarchyReport(activeTopologyId);
      } else {
        const targetLayout = await apiClient.getTopologyById(targetId);
        await apiClient.saveTopologyById(
          targetId,
          {
            name: trimmed,
            description: targetLayout.description,
            parentTopologyId: targetLayout.parentTopologyId,
            viewLevel: targetLayout.viewLevel,
            nodes: targetLayout.nodes,
            edges: targetLayout.edges,
          },
          { syncParent: Boolean(targetLayout.parentTopologyId) },
        );
        await loadTopologyList();
        await loadHierarchyReport(activeTopologyId);
      }
      showToast(`Hoja renombrada a "${trimmed}".`);
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    }
  };

  const handleDeleteView = async (targetId?: string, targetName?: string) => {
    const idToDelete = targetId ?? activeTopologyId;
    const nameToDelete = targetName ?? activeTopologyName;
    if (!canEdit || idToDelete === 'default') return;
    if (!window.confirm(`¿Eliminar la hoja '${nameToDelete}'?`)) return;
    setError(null);
    try {
      await apiClient.deleteTopology(idToDelete);
      await loadTopologyList();
      if (idToDelete === activeTopologyId) {
        await loadTopology(parentTopologyId ?? 'default');
      } else {
        await loadHierarchyReport(activeTopologyId);
      }
      showToast(`Hoja "${nameToDelete}" eliminada.`);
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    }
  };

  const handleRunDrc = useCallback(async () => {
    setDrcOpen(true);
    setDrcLoading(true);
    setDrcError(null);
    try {
      if (dirty && canEdit) {
        await apiClient.saveTopologyById(activeTopologyId, buildPersistPayloadRef.current(), {
          syncParent: Boolean(parentTopologyId),
        });
        setDirty(false);
      }
      const report = await apiClient.getTopologyDrc();
      setDrcReport(report);
    } catch (err) {
      setDrcError(err instanceof Error ? err.message : String(err));
    } finally {
      setDrcLoading(false);
    }
  }, [activeTopologyId, canEdit, dirty, parentTopologyId]);

  const handleNavigateDrcFinding = useCallback(
    async (finding: NonNullable<TopologyDrcReport['findings']>[number]) => {
      if (finding.topologyId && finding.topologyId !== activeTopologyId) {
        await handleNavigateWithAutoSaveRef.current(finding.topologyId);
      }
      if (finding.edgeId) {
        setSelectedEdgeId(finding.edgeId);
        setSelectedNodeId(null);
        setInspectorOpen(true);
      } else if (finding.nodeId) {
        setSelectedNodeId(finding.nodeId);
        setSelectedEdgeId(null);
        setInspectorOpen(true);
      }
    },
    [activeTopologyId],
  );

  const handleAutoLayout = () => {
    if (!canEdit) return;
    const nodeHeights = new Map<string, number>();
    const nodeSizes = new Map<string, { width: number; height: number }>();

    for (const node of nodes) {
      const size = estimateNodeSize(
        node.data.kind,
        node.data.inputPorts,
        node.data.outputPorts,
        node.data.totalPortCount,
        node.data.boundaryPorts?.length ?? 0,
        node.data.roomWidth,
        node.data.roomHeight,
      );
      nodeHeights.set(node.id, size.height);
      nodeSizes.set(node.id, size);
    }

    const layoutInputs = nodes.map((n) => {
      const meta = deviceNodeMetas.get(n.id) ?? virtualNodes.find((v) => v.deviceId === n.id);
      return {
        ...meta,
        deviceId: n.id,
        x: n.position.x,
        y: n.position.y,
        kind: n.data.kind,
        label: n.data.name,
      };
    });

    const positions = computeHierarchicalLayout(layoutInputs, edgeMetas, nodeHeights);
    const roomBounds = computeRoomContainerBounds(layoutInputs, positions, nodeSizes);

    setVirtualNodes((prev) =>
      prev.map((v) => {
        const rb = roomBounds.get(v.deviceId);
        return rb ? { ...v, x: rb.x, y: rb.y, width: rb.width, height: rb.height } : v;
      }),
    );

    setNodes((current) =>
      current.map((node) => {
        const rb = roomBounds.get(node.id);
        if (rb) {
          savedPositionsRef.current.set(node.id, { x: rb.x, y: rb.y });
          return {
            ...node,
            position: { x: rb.x, y: rb.y },
            data: { ...node.data, roomWidth: rb.width, roomHeight: rb.height },
          };
        }
        const nextPos = positions.get(node.id);
        if (!nextPos) return node;
        savedPositionsRef.current.set(node.id, nextPos);
        return { ...node, position: nextPos };
      }),
    );
    setDirty(true);
  };

  const handleUpdateEdge = (edgeId: string, patch: Partial<TopologyEdge>) => {
    if (!canEdit) return;
    setEdgeMetas((prev) => prev.map((e) => (e.id === edgeId ? { ...e, ...patch } : e)));
    setDirty(true);
  };

  const handleRemoveEdge = (edgeId: string) => {
    if (!canEdit) return;
    setEdgeMetas((prev) => prev.filter((e) => e.id !== edgeId));
    setSelectedEdgeId(null);
    if (traceTarget?.kind === 'edge' && traceTarget.edgeId === edgeId) setTraceTarget(null);
    setDirty(true);
  };

  const handleUpdateDeviceNodeMeta = (deviceId: string, patch: Partial<TopologyNodePosition>) => {
    if (!canEdit) return;
    const flowNode = nodes.find((n) => n.id === deviceId);
    setDeviceNodeMetas((prev) => {
      const next = new Map(prev);
      const existing = next.get(deviceId) ?? {
        deviceId,
        x: flowNode?.position.x ?? 0,
        y: flowNode?.position.y ?? 0,
        kind: 'Device' as const,
      };
      next.set(deviceId, { ...existing, ...patch });
      return next;
    });
    setDirty(true);
  };

  const handleUpdateVirtualNode = (deviceId: string, patch: Partial<TopologyNodePosition>) => {
    if (!canEdit) return;
    setVirtualNodes((prev) => prev.map((v) => (v.deviceId === deviceId ? { ...v, ...patch } : v)));
    setDirty(true);
  };

  const handleRemoveVirtualNode = (deviceId: string) => {
    if (!canEdit) return;
    setVirtualNodes((prev) => prev.filter((v) => v.deviceId !== deviceId));
    setEdgeMetas((prev) =>
      prev.filter((e) => e.sourceDeviceId !== deviceId && e.targetDeviceId !== deviceId),
    );
    savedPositionsRef.current.delete(deviceId);
    setSelectedNodeId(null);
    setDirty(true);
  };

  const handleExportJson = () => {
    const payload = { id: activeTopologyId, ...buildPersistPayload() };
    const blob = new Blob([JSON.stringify(payload, null, 2)], { type: 'application/json' });
    const url = URL.createObjectURL(blob);
    const link = document.createElement('a');
    link.href = url;
    link.download = `topology-${activeTopologyId}.json`;
    link.click();
    URL.revokeObjectURL(url);
  };

  const handleImportJson = async (event: ChangeEvent<HTMLInputElement>) => {
    const file = event.target.files?.[0];
    event.target.value = '';
    if (!file || !canEdit) return;
    try {
      const text = await file.text();
      const parsed = JSON.parse(text) as Partial<TopologyLayout>;
      if (!Array.isArray(parsed.nodes) || !Array.isArray(parsed.edges)) {
        throw new Error('Invalid topology JSON: expected "nodes" and "edges" arrays.');
      }
      applyLayoutData({
        nodes: parsed.nodes,
        edges: parsed.edges,
        updatedAt: new Date().toISOString(),
        id: activeTopologyId,
        name: parsed.name ?? activeTopologyName,
        description: parsed.description ?? activeTopologyDescription,
        parentTopologyId: parsed.parentTopologyId ?? parentTopologyId,
        viewLevel: parsed.viewLevel ?? activeViewLevel,
      });
      setDirty(true);
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    }
  };

  const handleCanvasDragOver = (e: DragEvent<HTMLDivElement>) => {
    if (!canEdit) return;
    if (e.dataTransfer.types.includes(BROADCAST_DRAG_MIME)) {
      e.preventDefault();
      e.dataTransfer.dropEffect = 'copy';
    }
  };

  const handleCanvasDrop = (e: DragEvent<HTMLDivElement>) => {
    if (!canEdit) return;
    const raw = e.dataTransfer.getData(BROADCAST_DRAG_MIME);
    if (!raw) return;
    e.preventDefault();
    try {
      const payload = JSON.parse(raw) as CadDragPayload;
      const flowPos = screenToFlowPosition({ x: e.clientX, y: e.clientY });
      if (payload.source === 'device') {
        placeDeviceAt(payload.deviceId, flowPos.x, flowPos.y);
      } else {
        void placePrimitiveAt(payload, flowPos.x, flowPos.y);
      }
    } catch {
      // Ignore invalid drag data.
    }
  };

  const handleQuickAddSelect = (sel: QuickAddSelection, flowX: number, flowY: number) => {
    if (sel.source === 'device' && sel.deviceId) {
      placeDeviceAt(sel.deviceId, flowX, flowY);
    } else if (sel.source === 'primitive' && sel.kind) {
      void placePrimitiveAt(
        { source: 'primitive', kind: sel.kind, direction: sel.direction, label: sel.label || sel.kind },
        flowX,
        flowY,
      );
    }
  };

  const selectedNodePosition: TopologyNodePosition | null = useMemo(() => {
    if (!selectedNodeId) return null;
    const virtual = virtualNodes.find((v) => v.deviceId === selectedNodeId);
    if (virtual) return virtual;
    const dev = devicesById.get(selectedNodeId);
    if (!dev) return null;
    const meta = deviceNodeMetas.get(selectedNodeId);
    const flowNode = nodes.find((n) => n.id === selectedNodeId);
    return {
      ...meta,
      deviceId: dev.id,
      x: flowNode?.position.x ?? 0,
      y: flowNode?.position.y ?? 0,
      kind: 'Device',
      label: meta?.label || dev.name,
    };
  }, [selectedNodeId, virtualNodes, devicesById, deviceNodeMetas, nodes]);

  const selectedEdgeMeta = useMemo(
    () => (selectedEdgeId ? edgeMetas.find((e) => e.id === selectedEdgeId) ?? null : null),
    [selectedEdgeId, edgeMetas],
  );

  useEffect(() => {
    if (!selectedEdgeMeta) {
      setLinkValidation(null);
      return;
    }
    const srcBp = blueprintsByDeviceId.get(selectedEdgeMeta.sourceDeviceId);
    const dstBp = blueprintsByDeviceId.get(selectedEdgeMeta.targetDeviceId);
    const srcPort =
      selectedEdgeMeta.sourcePortIndex !== null && selectedEdgeMeta.sourcePortIndex !== undefined
        ? srcBp?.ports?.find((p) => p.direction === 'Output' && p.index === selectedEdgeMeta.sourcePortIndex)
        : undefined;
    const dstPort =
      selectedEdgeMeta.targetPortIndex !== null && selectedEdgeMeta.targetPortIndex !== undefined
        ? dstBp?.ports?.find((p) => p.direction === 'Input' && p.index === selectedEdgeMeta.targetPortIndex)
        : undefined;

    setLinkValidation(validatePortMediaLocal(srcPort, dstPort));
    if (!srcBp?.id && !dstBp?.id) return;

    let cancelled = false;
    void apiClient
      .validateTopologyLink({
        sourceBlueprintId: srcBp?.id ?? null,
        sourcePortIndex: selectedEdgeMeta.sourcePortIndex ?? null,
        sourceMediaType: srcPort?.mediaType ?? null,
        targetBlueprintId: dstBp?.id ?? null,
        targetPortIndex: selectedEdgeMeta.targetPortIndex ?? null,
        targetMediaType: dstPort?.mediaType ?? null,
      })
      .then((res) => {
        if (!cancelled) setLinkValidation(res);
      })
      .catch(() => {});
    return () => {
      cancelled = true;
    };
  }, [selectedEdgeMeta, blueprintsByDeviceId]);

  useEffect(() => {
    if (!loaded) return;
    let nodeId: string | null = null;
    let portIndex: number | null | undefined = null;
    let direction: 'in' | 'out' = 'in';
    let level = 'Video';

    if (selectedEdgeMeta) {
      nodeId = selectedEdgeMeta.targetDeviceId;
      portIndex = selectedEdgeMeta.targetPortIndex;
      direction = 'in';
      level = selectedEdgeMeta.level || 'Video';
    } else if (selectedNodeId) {
      nodeId = selectedNodeId;
      direction = 'out';
    }
    if (!nodeId) {
      setProbeResult(null);
      return;
    }

    let cancelled = false;
    void apiClient
      .probeTopologyPoint(activeTopologyId, { nodeId, portIndex, direction, level })
      .then((res) => {
        if (!cancelled) setProbeResult(res);
      })
      .catch(() => {
        if (!cancelled) setProbeResult(null);
      });
    return () => {
      cancelled = true;
    };
  }, [loaded, activeTopologyId, selectedNodeId, selectedEdgeMeta, signalEssenceSeq, crosspointsByDevice, alarms]);

  return (
    <section className="panel topology-panel">
      <div className="panel-header topology-header">
        <div>
          <div className="topology-title-row">
            <h2>Signal Flow Topology</h2>
            {canEdit && !kioskMode && (
              renamingActiveSheet ? (
                <form
                  className="bc-inline-rename-form"
                  onSubmit={(e) => {
                    e.preventDefault();
                    const trimmed = activeSheetNameDraft.trim();
                    setRenamingActiveSheet(false);
                    if (trimmed && trimmed !== activeTopologyName) {
                      void handleRenameSheet(activeTopologyId, trimmed);
                    }
                  }}
                >
                  <input
                    type="text"
                    value={activeSheetNameDraft}
                    autoFocus
                    aria-label="Renombrar hoja actual"
                    onChange={(e) => setActiveSheetNameDraft(e.target.value)}
                    onKeyDown={(e) => {
                      if (e.key === 'Escape') {
                        setRenamingActiveSheet(false);
                      }
                    }}
                  />
                  <button type="submit" className="btn btn-primary btn-xs">
                    ✓
                  </button>
                  <button
                    type="button"
                    className="btn btn-secondary btn-xs"
                    onClick={() => setRenamingActiveSheet(false)}
                  >
                    ✕
                  </button>
                </form>
              ) : (
                <button
                  type="button"
                  className="btn btn-secondary btn-xs"
                  title={`Renombrar hoja actual (${activeTopologyName})`}
                  onClick={() => {
                    setActiveSheetNameDraft(activeTopologyName);
                    setRenamingActiveSheet(true);
                  }}
                >
                  ✎ {activeTopologyName}
                </button>
              )
            )}
            {!canEdit && <span className="badge badge-info">{kioskMode ? 'Kiosk' : 'Read-Only'}</span>}
          </div>
          {!kioskMode && (
            <p className="panel-subtitle">
              CAD Broadcast: arrastra equipos/puertos desde la librería · clic derecho o <kbd>A</kbd> para insertar · <kbd>Ctrl+G</kbd> encapsula.
              {lastSavedAt ? ` Guardado ${new Date(lastSavedAt).toLocaleTimeString()}.` : ''}
            </p>
          )}
        </div>

        <div className="topology-toolbar">
          {!kioskMode && (
            <button
              type="button"
              className={`btn btn-sm ${workbenchOpen ? 'btn-primary' : 'btn-secondary'}`}
              onClick={() => setWorkbenchOpen((prev) => !prev)}
            >
              {workbenchOpen ? 'Hide Workbench' : 'Workbench'}
            </button>
          )}

          {canEdit && (
            <>
              <button
                type="button"
                className="btn btn-secondary btn-sm"
                title="Cambiar nivel de vista entre Macro y Detail"
                onClick={() => {
                  setActiveViewLevel((prev) => (prev === 'Macro' ? 'Detail' : 'Macro'));
                  setDirty(true);
                }}
              >
                {activeViewLevel === 'Macro' ? 'Level: Macro' : 'Level: Detail'}
              </button>
              {activeTopologyId !== 'default' && (
                <button type="button" className="btn btn-secondary btn-sm" onClick={() => void handleDeleteView()}>
                  Delete Sheet
                </button>
              )}
            </>
          )}

          <button
            type="button"
            className={`btn btn-sm ${busMode ? 'btn-primary' : 'btn-secondary'}`}
            onClick={() => setBusMode((prev) => !prev)}
          >
            {busMode ? 'Bus: On' : 'Bus: Off'}
          </button>

          <button
            type="button"
            className={`btn btn-sm ${showImpact ? 'btn-primary' : 'btn-secondary'}`}
            onClick={() => setShowImpact((prev) => !prev)}
          >
            {showImpact ? 'Impact: On' : 'Impact: Off'}
          </button>

          <button
            type="button"
            className={`btn btn-sm ${traceMode ? 'btn-primary' : 'btn-secondary'}`}
            onClick={() => setTraceMode((prev) => !prev)}
          >
            {traceMode ? 'Trace: On' : 'Trace Mode'}
          </button>

          {activeTrace && (
            <button type="button" className="btn btn-secondary btn-sm" onClick={() => setTraceTarget(null)}>
              Clear Trace
            </button>
          )}

          {canEdit && (
            <>
              <button
                type="button"
                className="btn btn-secondary btn-sm"
                onClick={handleAutoLayout}
                disabled={nodes.length === 0}
              >
                Auto Layout
              </button>
              <button
                type="button"
                className="btn btn-secondary btn-sm"
                title="Cableado multi-puerto rápido en bus compartido"
                disabled={nodes.length < 2}
                onClick={() => setAutoBusOpen(true)}
              >
                Auto-Bus
              </button>
            </>
          )}

          {!kioskMode && (
            <button
              type="button"
              className={`btn btn-sm ${drcOpen ? 'btn-primary' : 'btn-secondary'}`}
              title="Design Rule Check (DRC) global de planta"
              onClick={() => void handleRunDrc()}
            >
              DRC
              {drcReport && (drcReport.errorCount > 0 || drcReport.warningCount > 0)
                ? ` (${drcReport.errorCount}E/${drcReport.warningCount}W)`
                : ''}
            </button>
          )}

          <button type="button" className="btn btn-secondary btn-sm" onClick={handleExportJson}>
            JSON
          </button>

          <button
            type="button"
            className="btn btn-secondary btn-sm"
            title="Exportar esquema vectorial SVG con cajetín broadcast"
            onClick={() => {
              const svg = buildTopologySvgString({
                sheetName: activeTopologyName,
                sheetId: activeTopologyId,
                viewLevel: activeViewLevel,
                nodes,
                edges: edgeMetas,
                nodePositionsById: allNodePositionsById,
                busEnabled: busMode,
              });
              downloadTextFile(
                `${sanitizeExportFileName(activeTopologyName)}.svg`,
                svg,
                'image/svg+xml;charset=utf-8',
              );
            }}
          >
            SVG
          </button>

          <button
            type="button"
            className="btn btn-secondary btn-sm"
            title="Imprimir o guardar como PDF apaisado"
            onClick={() => {
              const svg = buildTopologySvgString({
                sheetName: activeTopologyName,
                sheetId: activeTopologyId,
                viewLevel: activeViewLevel,
                nodes,
                edges: edgeMetas,
                nodePositionsById: allNodePositionsById,
                busEnabled: busMode,
              });
              printTopologySvg(svg, `${activeTopologyName} — Signal Flow`);
            }}
          >
            PDF
          </button>

          <button
            type="button"
            className="btn btn-secondary btn-sm"
            title="Exportar listado de cables (Cable Schedule CSV)"
            onClick={() => {
              const csv = buildCableScheduleCsv({
                sheetName: activeTopologyName,
                edges: edgeMetas,
                nodesById: allNodePositionsById,
                edgeSignals,
              });
              downloadTextFile(
                `${sanitizeExportFileName(activeTopologyName)}-cable-schedule.csv`,
                csv,
                'text/csv;charset=utf-8',
              );
            }}
          >
            CSV Cables
          </button>

          {canEdit && (
            <>
              <button type="button" className="btn btn-secondary btn-sm" onClick={() => fileInputRef.current?.click()}>
                Import
              </button>
              <input
                ref={fileInputRef}
                type="file"
                accept="application/json"
                hidden
                onChange={(e) => void handleImportJson(e)}
              />
            </>
          )}

          <button
            type="button"
            className="btn btn-secondary btn-sm"
            onClick={() => setInspectorOpen((prev) => !prev)}
          >
            {inspectorOpen ? 'Hide Inspector' : 'Inspector'}
          </button>

          {canEdit && (
            <span
              className={`bc-autosave-pill mono bc-autosave-${autoSaveStatus}`}
              title="Los cambios de Signal Flow se guardan automáticamente"
            >
              {autoSaveStatus === 'saving'
                ? 'Guardando…'
                : autoSaveStatus === 'pending'
                  ? 'Pendiente…'
                  : autoSaveStatus === 'error'
                    ? 'Error al guardar'
                    : lastSavedAt
                      ? `✓ ${new Date(lastSavedAt).toLocaleTimeString()}`
                      : '✓ Guardado'}
            </span>
          )}

          {canEdit && (
            <button
              type="button"
              className={`btn btn-sm ${dirty ? 'btn-primary' : 'btn-secondary'}`}
              onClick={() => void handleSave()}
              disabled={saving || !loaded}
            >
              {saving ? 'Saving…' : dirty ? 'Save *' : 'Save'}
            </button>
          )}
        </div>
      </div>

      <TopologyBreadcrumbs
        breadcrumbs={breadcrumbs}
        activeTopologyId={activeTopologyId}
        activeTopologyName={activeTopologyName}
        activeViewLevel={activeViewLevel}
        mismatches={hierarchyMismatches}
        canEdit={canEdit}
        onNavigate={(id) => void handleNavigateWithAutoSave(id)}
        onSyncBoundaries={() => void handleSyncBoundaries()}
      />

      <div className="topology-signal-legend">
        {SIGNAL_TYPES.map((sig) => {
          const style = getSignalTypeStyle(sig);
          return (
            <span key={sig} className="legend-item">
              <span
                className="legend-line"
                style={{
                  borderTopColor: style.stroke,
                  borderTopStyle: style.strokeDasharray ? 'dashed' : 'solid',
                }}
              />
              {style.label}
            </span>
          );
        })}
        <span className="legend-item bc-nc-legend">
          <span className="bc-nc-pill mono">NC</span> No conectado
        </span>
      </div>

      {externalUpdatePending && (
        <div className="banner-info">
          <span>Another user updated the topology layout.</span>
          <button
            type="button"
            className="btn btn-secondary btn-sm"
            onClick={() => void loadTopology(activeTopologyId)}
          >
            Reload Latest
          </button>
        </div>
      )}

      {error && <p className="inline-error">{error}</p>}

      <div
        className={[
          'topology-workspace',
          workbenchOpen && !kioskMode ? 'topology-workspace-3col' : '',
        ]
          .filter(Boolean)
          .join(' ')}
      >
        {workbenchOpen && !kioskMode && (
          <TopologyWorkbenchSidebar
            topologies={topologies}
            activeTopologyId={activeTopologyId}
            devices={devices}
            placedDeviceIds={placedDeviceIds}
            canEdit={canEdit}
            onNavigateSheet={(id) => void handleNavigateWithAutoSave(id)}
            onCreateSheet={handleCreateSheetFromSidebar}
            onRenameSheet={handleRenameSheet}
            onDeleteSheet={(id, name) => handleDeleteView(id, name)}
            onQuickAddPrimitive={(payload) => {
              const center = getCanvasCenterFlowCoords();
              void placePrimitiveAt(payload, center.x - 120, center.y - 40);
            }}
            onQuickPlaceDevice={(deviceId) => {
              const center = getCanvasCenterFlowCoords();
              placeDeviceAt(deviceId, center.x - 160, center.y - 80);
            }}
          />
        )}

        <div
          ref={canvasWrapRef}
          className="topology-canvas"
          onDragOver={handleCanvasDragOver}
          onDrop={handleCanvasDrop}
        >
          <ReactFlow
            nodes={nodes}
            edges={edges}
            nodeTypes={NODE_TYPES}
            edgeTypes={EDGE_TYPES}
            nodesDraggable={canEdit}
            nodesConnectable={canEdit}
            elementsSelectable
            onNodesChange={onNodesChange}
            onEdgesChange={onEdgesChange}
            onNodeDragStart={() => {
              setIsDraggingNode(true);
              portHover.dismiss();
            }}
            onNodeDrag={(_, draggedNode) => {
              if (!canEdit || draggedNode.data.kind === 'Group') {
                setDropTargetSubsystemId(null);
                setDropTargetRoomId(null);
                return;
              }
              const size = estimateNodeSize(
                draggedNode.data.kind,
                draggedNode.data.inputPorts,
                draggedNode.data.outputPorts,
                draggedNode.data.totalPortCount,
                draggedNode.data.boundaryPorts?.length ?? 0,
              );
              const center = {
                x: draggedNode.position.x + (draggedNode.measured?.width ?? size.width) / 2,
                y: draggedNode.position.y + (draggedNode.measured?.height ?? size.height) / 2,
              };
              const subHit =
                draggedNode.data.kind === 'Device' || draggedNode.data.kind === 'VirtualSource' || draggedNode.data.kind === 'VirtualDestination'
                  ? findDropSubsystem(center, getSubsystemSpatialRects(), draggedNode.id)
                  : null;
              setDropTargetSubsystemId(subHit);
              setDropTargetRoomId(subHit ? null : findContainingRoom(center, getRoomSpatialRects()));
            }}
            onNodeDragStop={(_, draggedNode) => {
              setIsDraggingNode(false);
              const hitSubId = dropTargetSubsystemId;
              const hitRoomId = dropTargetRoomId;
              setDropTargetSubsystemId(null);
              setDropTargetRoomId(null);
              if (!canEdit) return;

              const finalX = Math.round(draggedNode.position.x * 100) / 100;
              const finalY = Math.round(draggedNode.position.y * 100) / 100;
              savedPositionsRef.current.set(draggedNode.id, { x: finalX, y: finalY });

              // Always persist Group (Room) position drags as well.
              if (draggedNode.data.kind === 'Group') {
                setVirtualNodes((prev) =>
                  prev.map((v) =>
                    v.deviceId === draggedNode.id ? { ...v, x: finalX, y: finalY } : v,
                  ),
                );
                setDragSaveSeq((s) => s + 1);
                setDirty(true);
                return;
              }

              // Phase 2B: Drag-into-Block
              if (hitSubId && draggedNode.id !== hitSubId && (draggedNode.data.kind === 'Device' || draggedNode.data.kind === 'VirtualSource' || draggedNode.data.kind === 'VirtualDestination')) {
                const subNode = virtualNodes.find((v) => v.deviceId === hitSubId);
                if (subNode?.childTopologyId) {
                  void (async () => {
                    try {
                      const child = await apiClient.getTopologyById(subNode.childTopologyId!);
                      const parentLayout: TopologyLayout = {
                        id: activeTopologyId,
                        name: activeTopologyName,
                        description: activeTopologyDescription,
                        parentTopologyId,
                        viewLevel: activeViewLevel,
                        nodes: buildPersistPayloadRef.current().nodes,
                        edges: edgeMetas,
                        updatedAt: new Date().toISOString(),
                      };
                      const moved = moveNodeIntoSubsystem(parentLayout, child, draggedNode.id, hitSubId);
                      await apiClient.saveTopologyById(child.id!, {
                        name: moved.childLayout.name,
                        description: moved.childLayout.description,
                        parentTopologyId: activeTopologyId,
                        viewLevel: moved.childLayout.viewLevel ?? 'Detail',
                        nodes: moved.childLayout.nodes,
                        edges: moved.childLayout.edges,
                      });
                      const savedParent = await apiClient.saveTopologyById(activeTopologyId, {
                        name: moved.parentLayout.name,
                        description: moved.parentLayout.description,
                        parentTopologyId: moved.parentLayout.parentTopologyId,
                        viewLevel: moved.parentLayout.viewLevel,
                        nodes: moved.parentLayout.nodes,
                        edges: moved.parentLayout.edges,
                      });
                      applyLayoutData(savedParent);
                      await loadTopologyList();
                      await loadHierarchyReport(activeTopologyId);
                      showToast(
                        `"${draggedNode.data.name}" movido dentro de "${subNode.label || subNode.deviceId}" (${moved.createdPins} puertos creados).`,
                        child.id!,
                      );
                    } catch (err) {
                      setError(err instanceof Error ? err.message : String(err));
                    }
                  })();
                  return;
                }
              }

              // Phase 1C: Drag-into-Room auto-assignment + exact position sync
              if (draggedNode.data.kind === 'Device') {
                setDeviceNodeMetas((prev) => {
                  const curr = prev.get(draggedNode.id);
                  const next = new Map(prev);
                  next.set(draggedNode.id, {
                    ...(curr ?? { deviceId: draggedNode.id, x: finalX, y: finalY, kind: 'Device' }),
                    x: finalX,
                    y: finalY,
                    groupId: hitRoomId,
                  });
                  return next;
                });
              } else {
                setVirtualNodes((prev) =>
                  prev.map((v) =>
                    v.deviceId === draggedNode.id ? { ...v, x: finalX, y: finalY, groupId: hitRoomId } : v,
                  ),
                );
              }

              setDragSaveSeq((s) => s + 1);
              setDirty(true);
            }}
            onNodesDelete={(deletedNodes) => {
              if (!canEdit || deletedNodes.length === 0) return;
              const deletedIds = new Set(deletedNodes.map((n) => n.id));

              for (const id of deletedIds) {
                savedPositionsRef.current.delete(id);
              }

              setVirtualNodes((prev) => prev.filter((v) => !deletedIds.has(v.deviceId)));
              setDeviceNodeMetas((prev) => {
                const next = new Map(prev);
                if (isUninitializedDefault) {
                  visibleDevices.forEach((dev, idx) => {
                    if (!deletedIds.has(dev.id) && !next.has(dev.id)) {
                      const pos = savedPositionsRef.current.get(dev.id) ?? defaultGridPosition(idx);
                      next.set(dev.id, {
                        deviceId: dev.id,
                        x: pos.x,
                        y: pos.y,
                        kind: 'Device',
                        label: dev.name,
                      });
                    }
                  });
                }
                for (const id of deletedIds) {
                  next.delete(id);
                }
                return next;
              });
              if (isUninitializedDefault) {
                setIsUninitializedDefault(false);
              }

              setEdgeMetas((prev) =>
                prev.filter(
                  (e) =>
                    !deletedIds.has(e.sourceDeviceId) && !deletedIds.has(e.targetDeviceId),
                ),
              );
              setSelectedNodeId((prev) => (prev && deletedIds.has(prev) ? null : prev));
              setDragSaveSeq((s) => s + 1);
              setDirty(true);
            }}
            onEdgesDelete={(deletedEdges) => {
              if (!canEdit) return;
              const removedIds = new Set(deletedEdges.map((e) => e.id));
              setEdgeMetas((prev) => prev.filter((e) => !removedIds.has(e.id)));
              setSelectedEdgeId(null);
              setDirty(true);
            }}
            onConnect={(connection: Connection) => {
              if (
                !canEdit ||
                !connection.source ||
                !connection.target ||
                connection.source === connection.target
              ) {
                return;
              }
              const parsedSrcBp = parseBoundaryHandleId(connection.sourceHandle);
              const parsedDstBp = parseBoundaryHandleId(connection.targetHandle);
              const parsedSrc = parsedSrcBp ? null : parsePortHandleId(connection.sourceHandle);
              const parsedDst = parsedDstBp ? null : parsePortHandleId(connection.targetHandle);
              const srcPortIndex = parsedSrc?.direction === 'out' ? parsedSrc.index : null;
              const dstPortIndex = parsedDst?.direction === 'in' ? parsedDst.index : null;

              const srcPorts = portsDisplayByDevice.get(connection.source)?.allOutputs ?? [];
              const dstPorts = portsDisplayByDevice.get(connection.target)?.allInputs ?? [];
              const srcPortMeta = srcPorts.find((p) => p.handleId === connection.sourceHandle);
              const dstPortMeta = dstPorts.find((p) => p.handleId === connection.targetHandle);
              const targetDevice = devicesById.get(connection.target);
              const resolvedSrcMedia: PortMediaType | undefined =
                srcPortMeta?.mediaType ?? (parsedSrc?.group === 'serial' ? 'Rs422' : undefined);
              const resolvedDstMedia: PortMediaType | undefined =
                dstPortMeta?.mediaType ?? (targetDevice?.capabilities.includes('TallyDisplay') ? 'TslUmd' : undefined);

              let defaultSignalType: SignalType = inferSignalTypeFromPortMedia(
                resolvedSrcMedia,
                resolvedDstMedia,
              );
              if (defaultSignalType === 'Generic' && (srcPortIndex !== null || dstPortIndex !== null)) {
                defaultSignalType = targetDevice?.capabilities.includes('TallyDisplay') ? 'Tally' : 'Sdi';
              }

              const srcNodeMeta = virtualNodes.find((v) => v.deviceId === connection.source);
              const dstNodeMeta = virtualNodes.find((v) => v.deviceId === connection.target);

              const srcBpPort =
                srcPortIndex !== null
                  ? blueprintsByDeviceId
                      .get(connection.source)
                      ?.ports?.find((p) => p.direction === 'Output' && p.index === srcPortIndex) ?? null
                  : null;
              const dstBpPort =
                dstPortIndex !== null
                  ? blueprintsByDeviceId
                      .get(connection.target)
                      ?.ports?.find((p) => p.direction === 'Input' && p.index === dstPortIndex) ?? null
                  : null;

              const srcBoundarySig = parsedSrcBp
                ? srcNodeMeta?.boundaryPorts?.find((b) => b.id === parsedSrcBp.boundaryPortId)?.signalType
                : srcNodeMeta?.kind === 'OffPageConnector'
                  ? srcNodeMeta.signalType
                  : undefined;
              const dstBoundarySig = parsedDstBp
                ? dstNodeMeta?.boundaryPorts?.find((b) => b.id === parsedDstBp.boundaryPortId)?.signalType
                : dstNodeMeta?.kind === 'OffPageConnector'
                  ? dstNodeMeta.signalType
                  : undefined;

              if (srcBpPort && dstBpPort) {
                const compat = validatePortMediaLocal(srcBpPort, dstBpPort);
                if (!compat.isCompatible) {
                  setError(
                    compat.warningMessage ??
                      'Conexión bloqueada: tipos de señal o protocolo incompatibles entre puertos.',
                  );
                  return;
                }
              } else if (srcBpPort && dstBoundarySig && !isSignalTypeCompatibleWithPort(dstBoundarySig, srcBpPort)) {
                setError(
                  `Conexión bloqueada: la salida ${srcBpPort.label} (${srcBpPort.mediaType}) no admite señal ${dstBoundarySig}.`,
                );
                return;
              } else if (dstBpPort && srcBoundarySig && !isSignalTypeCompatibleWithPort(srcBoundarySig, dstBpPort)) {
                setError(
                  `Conexión bloqueada: la entrada ${dstBpPort.label} (${dstBpPort.mediaType}) no admite señal ${srcBoundarySig}.`,
                );
                return;
              }

              const finalizeEdge = (
                srcBpId: string | null,
                dstBpId: string | null,
              ) => {
                const edgeLevel = parsedSrc
                  ? levelFromGroup(parsedSrc.group)
                  : parsedDst
                    ? levelFromGroup(parsedDst.group)
                    : 'Video';
                const wireLabel = resolveWireLabel(
                  {
                    id: 'tmp',
                    sourceDeviceId: connection.source!,
                    targetDeviceId: connection.target!,
                    signalType: defaultSignalType,
                  },
                  edgeMetas.length,
                );
                const newMeta: TopologyEdge = {
                  id: `edge-${connection.source}-${srcBpId ?? srcPortIndex ?? 'd'}-${connection.target}-${
                    dstBpId ?? dstPortIndex ?? 'd'
                  }-${Date.now()}`,
                  sourceDeviceId: connection.source!,
                  targetDeviceId: connection.target!,
                  signalType: defaultSignalType,
                  sourcePortIndex: srcBpId ? null : srcPortIndex,
                  targetPortIndex: dstBpId ? null : dstPortIndex,
                  sourceBoundaryPortId: srcBpId,
                  targetBoundaryPortId: dstBpId,
                  level: edgeLevel,
                  wireLabel,
                };
                setEdgeMetas((prev) => [...prev, newMeta]);
                const sigStyle = getSignalTypeStyle(defaultSignalType);
                setEdges((eds) =>
                  addEdge(
                    {
                      id: newMeta.id,
                      source: newMeta.sourceDeviceId,
                      target: newMeta.targetDeviceId,
                      sourceHandle: srcBpId ? boundaryOutHandleId(srcBpId) : connection.sourceHandle ?? DEV_OUT_HANDLE,
                      targetHandle: dstBpId ? boundaryInHandleId(dstBpId) : connection.targetHandle ?? DEV_IN_HANDLE,
                      type: 'broadcastWire',
                      markerEnd: { type: MarkerType.ArrowClosed, color: sigStyle.stroke, width: 14, height: 14 },
                      data: {
                        signalType: defaultSignalType,
                        wireLabel,
                        isImpacted: false,
                        isTraced: false,
                        isDimmed: false,
                        stroke: sigStyle.stroke,
                        strokeWidth: sigStyle.strokeWidth,
                        busStrokeWidth: sigStyle.busStrokeWidth,
                        strokeDasharray: sigStyle.strokeDasharray,
                      },
                    } satisfies BroadcastFlowEdge,
                    eds,
                  ),
                );
                setSelectedEdgeId(newMeta.id);
                setSelectedNodeId(null);
                setInspectorOpen(true);
                setDirty(true);
              };

              // Drop-to-Pin on Subsystem generic handles: create dynamic boundary pin automatically.
              const needSrcPin = srcNodeMeta?.kind === 'Subsystem' && !parsedSrcBp;
              const needDstPin = dstNodeMeta?.kind === 'Subsystem' && !parsedDstBp;
              if (needSrcPin || needDstPin) {
                void (async () => {
                  let sPin = parsedSrcBp?.boundaryPortId ?? null;
                  let dPin = parsedDstBp?.boundaryPortId ?? null;
                  if (needSrcPin) {
                    const created = await handleAddBoundaryPinRef.current(
                      connection.source!,
                      'Output',
                      defaultSignalType,
                    );
                    sPin = created?.id ?? null;
                  }
                  if (needDstPin) {
                    const created = await handleAddBoundaryPinRef.current(
                      connection.target!,
                      'Input',
                      defaultSignalType,
                    );
                    dPin = created?.id ?? null;
                  }
                  finalizeEdge(sPin, dPin);
                })();
                return;
              }

              finalizeEdge(parsedSrcBp?.boundaryPortId ?? null, parsedDstBp?.boundaryPortId ?? null);
            }}
            onNodeClick={(_, node) => {
              setSelectedNodeId(node.id);
              setSelectedEdgeId(null);
              if (traceMode && node.data.kind !== 'Group') {
                setTraceTarget({
                  kind: 'node',
                  nodeId: node.id,
                  isOutputPort: node.data.kind !== 'VirtualDestination',
                  level: 'Video',
                });
              }
            }}
            onNodeDoubleClick={(_, node) => {
              if (node.data.childTopologyId) {
                void handleDrillDown(node.data.childTopologyId, node.id);
              } else if (node.data.kind === 'Subsystem' && canEdit) {
                void handleCreateSubdiagramForNode(node.id, node.data.name, {
                  openAfter: true,
                  skipPrompt: true,
                });
              } else if (node.data.kind === 'Device') {
                onInspectDevice(node.id);
              }
            }}
            onNodeContextMenu={(e, node) => {
              if (kioskMode || node.data.kind !== 'Device') return;
              e.preventDefault();
              const dev = devicesById.get(node.id);
              if (!dev) return;
              const cfg = routerConfigsByDevice[dev.id];
              setContextMenu({
                x: e.clientX,
                y: e.clientY,
                target: {
                  kind: 'node',
                  deviceId: dev.id,
                  deviceName: dev.name,
                  isVideohubConfigurable: dev.capabilities.includes('RouterConfigurationControl'),
                  takeMode: cfg?.takeMode,
                },
              });
            }}
            onPaneContextMenu={(e) => {
              if (!canEdit) return;
              e.preventDefault();
              const flow = screenToFlowPosition({ x: e.clientX, y: e.clientY });
              setContextMenu(null);
              setQuickAddMenu({
                screenX: e.clientX,
                screenY: e.clientY,
                flowX: flow.x,
                flowY: flow.y,
              });
            }}
            onMoveStart={() => {
              setContextMenu(null);
              setQuickAddMenu(null);
            }}
            onEdgeClick={(_, edge) => {
              setSelectedEdgeId(edge.id);
              setSelectedNodeId(null);
              if (traceMode) setTraceTarget({ kind: 'edge', edgeId: edge.id });
            }}
            onPaneClick={() => {
              setSelectedNodeId(null);
              setSelectedEdgeId(null);
              setContextMenu(null);
              setQuickAddMenu(null);
            }}
            fitView
            forceColorMode="dark"
            deleteKeyCode={canEdit ? ['Backspace', 'Delete'] : []}
          >
            <Background variant={BackgroundVariant.Dots} gap={18} size={1} color="#243041" />
            <Controls />
            <MiniMap
              pannable
              zoomable
              nodeColor={(node) => {
                const d = node.data as FlowNodeData | undefined;
                if (d?.kind === 'Group') return '#30363d';
                if (d?.kind === 'Subsystem') return '#38bdf8';
                if (d?.kind === 'OffPageConnector') return getSignalTypeStyle(d.signalType).stroke;
                if (d?.kind === 'VirtualSource' || d?.kind === 'VirtualDestination') return '#60a5fa';
                if (d?.health === 'connected') return '#2ea043';
                if (d?.health === 'warning') return '#d29922';
                return '#f85149';
              }}
            />
          </ReactFlow>

          {/* Phase 2A: Floating Encapsulate Selection Bar */}
          {canEdit && selectedEncapsulatableIds.length >= 2 && (
            <div className="bc-encapsulate-bar">
              {encapsulateModalOpen ? (
                <form
                  className="bc-encapsulate-form"
                  onSubmit={(e) => {
                    e.preventDefault();
                    void handleEncapsulateSelection(encapsulateDraftName);
                  }}
                >
                  <input
                    type="text"
                    autoFocus
                    placeholder="Nombre del bloque (ej. COFRE DIST-1)"
                    value={encapsulateDraftName}
                    onChange={(e) => setEncapsulateDraftName(e.target.value)}
                  />
                  <button type="submit" className="btn btn-primary btn-sm">
                    Crear Bloque
                  </button>
                  <button
                    type="button"
                    className="btn btn-secondary btn-sm"
                    onClick={() => setEncapsulateModalOpen(false)}
                  >
                    Cancelar
                  </button>
                </form>
              ) : (
                <button
                  type="button"
                  className="btn btn-primary btn-sm"
                  onClick={() => {
                    setEncapsulateDraftName('');
                    setEncapsulateModalOpen(true);
                  }}
                >
                  ⊞ Encapsular {selectedEncapsulatableIds.length} en Bloque (Ctrl+G)
                </button>
              )}
            </div>
          )}

          {toast && (
            <div className="bc-toast-banner" role="status">
              <span>{toast.message}</span>
              {toast.openChildId && (
                <button
                  type="button"
                  className="btn btn-primary btn-sm"
                  onClick={() => {
                    const id = toast.openChildId!;
                    setToast(null);
                    void handleDrillDown(id);
                  }}
                >
                  Abrir bloque
                </button>
              )}
              <button
                type="button"
                className="bc-toast-close"
                aria-label="Cerrar notificación"
                onClick={() => setToast(null)}
              >
                ×
              </button>
            </div>
          )}
        </div>

        {inspectorOpen && (
          <TopologyInspector
            selectedNode={selectedNodePosition}
            selectedEdge={selectedEdgeMeta}
            devicesById={devicesById}
            blueprintsByDeviceId={blueprintsByDeviceId}
            linkValidation={linkValidation}
            probeResult={probeResult}
            alarmsByDevice={alarmsByDevice}
            portsByDevice={portsByDevice}
            crosspointsByDevice={crosspointsByDevice}
            talliesByDevice={talliesByDevice}
            routerConfigsByDevice={routerConfigsByDevice}
            nodeLabelsById={nodeLabelsById}
            roomOptions={roomOptions}
            topologies={topologies}
            activeTrace={activeTrace}
            canEdit={canEdit}
            canOperate={canOperate}
            onUpdateEdge={handleUpdateEdge}
            onRemoveEdge={handleRemoveEdge}
            onUpdateDeviceNodeMeta={handleUpdateDeviceNodeMeta}
            onUpdateVirtualNode={handleUpdateVirtualNode}
            onRemoveVirtualNode={handleRemoveVirtualNode}
            onDrillDown={(childId, nodeId) => void handleDrillDown(childId, nodeId)}
            onCreateSubdiagram={(nodeId, title) =>
              void handleCreateSubdiagramForNode(nodeId, title, { openAfter: true, skipPrompt: true })
            }
            onSyncBoundaries={() => void handleSyncBoundaries()}
            onTraceNode={(nodeId, portIndex, isOutputPort, level) =>
              setTraceTarget({ kind: 'node', nodeId, portIndex, isOutputPort, level })
            }
            onTraceEdge={(edgeId) => setTraceTarget({ kind: 'edge', edgeId })}
            onClearTrace={() => setTraceTarget(null)}
            onInspectDevice={onInspectDevice}
            onDeleteDevice={
              onDeleteDevice
                ? async (deviceId) => {
                    await onDeleteDevice(deviceId);
                    setEdgeMetas((prev) =>
                      prev.filter((e) => e.sourceDeviceId !== deviceId && e.targetDeviceId !== deviceId),
                    );
                    setSelectedNodeId((curr) => (curr === deviceId ? null : curr));
                    setDirty(true);
                    void onHydrateLiveState(activeTopologyId);
                  }
                : undefined
            }
            onOpenVideohubSetup={onOpenVideohubSetup}
            onOpenSimulatorBench={onOpenSimulatorBench}
            onQuickRoute={onQuickRoute}
            onQuickToggleLock={onQuickToggleLock}
            onSetSignalState={onSetSignalState}
          />
        )}
      </div>

      {!kioskMode && quickAddMenu && canEdit && (
        <CanvasQuickAddMenu
          screenX={quickAddMenu.screenX}
          screenY={quickAddMenu.screenY}
          flowX={quickAddMenu.flowX}
          flowY={quickAddMenu.flowY}
          unplacedDevices={unplacedDevices}
          onClose={() => setQuickAddMenu(null)}
          onSelect={handleQuickAddSelect}
        />
      )}

      {!kioskMode && contextMenu && (
        <TopologyContextMenu
          x={contextMenu.x}
          y={contextMenu.y}
          target={contextMenu.target}
          role={effectiveRole}
          onClose={() => setContextMenu(null)}
          onProbePort={async (target) => {
            setSelectedNodeId(target.deviceId);
            setSelectedEdgeId(null);
            setInspectorOpen(true);
            const result = await apiClient.probeTopologyPoint(activeTopologyId, {
              nodeId: target.deviceId,
              portIndex: target.portIndex,
              direction: target.direction === 'Input' ? 'in' : 'out',
              level: target.level,
            });
            setProbeResult(result);
          }}
          onTracePort={(target) => {
            setTraceMode(true);
            setSelectedNodeId(target.deviceId);
            setSelectedEdgeId(null);
            setTraceTarget({
              kind: 'node',
              nodeId: target.deviceId,
              portIndex: target.portIndex,
              isOutputPort: target.direction === 'Output',
              level: target.level,
            });
          }}
          onRenameLabel={async (target, nextLabel) => {
            if (!onQuickSetPortLabel) return;
            await onQuickSetPortLabel(target.deviceId, {
              direction: target.direction,
              index: target.portIndex,
              label: nextLabel,
              level: target.level,
            });
          }}
          onConfigurePortLabel={
            onQuickConfigurePortLabel
              ? async (target, fixedLabel, mode) => {
                  const dev = devicesById.get(target.deviceId);
                  await onQuickConfigurePortLabel(target.deviceId, {
                    direction: target.direction,
                    portIndex: target.portIndex,
                    level: target.level,
                    fixedLabel,
                    mode,
                    syncToHardware: Boolean(
                      fixedLabel && dev?.capabilities.includes('RouterConfigurationControl'),
                    ),
                  });
                }
              : undefined
          }
          onToggleLock={async (target, isLocked, forceUnlock) => {
            if (!onQuickToggleLock) return;
            await onQuickToggleLock(
              target.deviceId,
              target.portIndex,
              isLocked,
              target.level,
              forceUnlock,
            );
          }}
          onToggleTakeMode={async (target) => {
            if (!onQuickSetTakeMode) return;
            await onQuickSetTakeMode(target.deviceId, { enabled: !target.takeMode });
          }}
          onOpenInternalSetup={(deviceId) => onOpenVideohubSetup?.(deviceId)}
          onOpenOperations={(deviceId) => onInspectDevice(deviceId)}
        />
      )}

      {!kioskMode && (
        <DrcReportDrawer
          open={drcOpen}
          loading={drcLoading}
          report={drcReport}
          error={drcError}
          onRefresh={() => void handleRunDrc()}
          onClose={() => setDrcOpen(false)}
          onNavigateFinding={(f) => void handleNavigateDrcFinding(f)}
        />
      )}

      {!kioskMode && canEdit && (
        <AutoBusPatchModal
          open={autoBusOpen}
          nodes={allNodePositions}
          portsDisplayByDevice={portsDisplayByDevice}
          blueprintsByDeviceId={blueprintsByDeviceId}
          onClose={() => setAutoBusOpen(false)}
          onApplyEdges={(newEdges) => {
            setEdgeMetas((prev) => [...prev, ...newEdges]);
            setDragSaveSeq((s) => s + 1);
            setDirty(true);
            showToast(`${newEdges.length} conexiones creadas en bus compartido.`);
          }}
        />
      )}

      {!kioskMode && (
        <PortSignalTooltip
          open={portHover.open}
          loading={portHover.loading}
          error={portHover.error}
          anchor={portHover.anchor}
          snapshot={portHover.snapshot}
          onMouseEnter={portHover.onTooltipMouseEnter}
          onMouseLeave={portHover.onTooltipMouseLeave}
          onPinInInspector={(snapshot) => {
            portHover.dismiss();
            setSelectedNodeId(snapshot.nodeId);
            setSelectedEdgeId(null);
            setInspectorOpen(true);
            void apiClient
              .probeTopologyPoint(activeTopologyId, {
                nodeId: snapshot.nodeId,
                portIndex: snapshot.portIndex,
                direction: snapshot.direction,
                level: snapshot.level,
              })
              .then(setProbeResult)
              .catch(() => {});
          }}
        />
      )}
    </section>
  );
}

export function TopologyView(props: TopologyViewProps) {
  return (
    <ReactFlowProvider>
      <TopologyViewInner {...props} />
    </ReactFlowProvider>
  );
}
