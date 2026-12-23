import { useCallback, useEffect, useMemo, useRef, useState, type ChangeEvent } from 'react';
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
  useUpdateNodeInternals,
  type Connection,
  type Edge,
  type Node,
  type NodeProps,
} from '@xyflow/react';
import '@xyflow/react/dist/style.css';
import { apiClient } from '../services/apiClient';
import {
  usePortTelemetryHover,
  type PortHoverAnchor,
  type PortHoverTarget,
} from '../hooks/usePortTelemetryHover';
import type {
  Alarm,
  AuthStatus,
  ConnectionState,
  Crosspoint,
  DeviceBlueprint,
  DeviceConfiguration,
  DeviceSummary,
  Parameter,
  PortCompatibilityResult,
  PortHardwareStatus,
  PortLabelMode,
  PortMediaType,
  ResolvedPortLabel,
  RouterConfigurationSnapshot,
  RouterLockOwnership,
  RouterPort,
  SerialPortDirection,
  SetPortLabelRequest,
  SetSignalStateRequest,
  SetTakeModeRequest,
  SignalEssence,
  SignalPresence,
  SignalProbeResult,
  SignalType,
  TopologyEdge,
  TopologyLayout,
  TopologyNodeKind,
  TopologyNodePosition,
  TopologySummary,
  UmdUpdate,
} from '../types/broadcast';
import {
  SIGNAL_TYPES,
  computeHierarchicalLayout,
  getSignalTypeStyle,
  inferSignalTypeFromPortMedia,
} from '../utils/topologyLayout';
import {
  computeFaultImpact,
  resolveLivePortSignal,
  traceSignalPath,
  type TraceTarget,
} from '../utils/signalPath';
import { formatPortMediaLabel, validatePortMediaLocal } from '../utils/portMedia';
import {
  TopologyContextMenu,
  type ContextRole,
  type TopologyContextTarget,
} from './TopologyContextMenu';
import { TopologyInspector } from './TopologyInspector';
import { PortSignalTooltip } from './PortSignalTooltip';

type NodeHealth = 'connected' | 'warning' | 'critical';

const DEV_IN_HANDLE = 'dev-in';
const DEV_OUT_HANDLE = 'dev-out';

type PortGroup = 'video' | 'monitoring' | 'serial' | 'aux';

const BANK_SIZE = 20;
const LARGE_NODE_PORT_THRESHOLD = 24;

function inputPortHandleId(index: number, group: PortGroup = 'video'): string {
  if (group === 'serial') return `in-ser-${index}`;
  if (group === 'aux') return `in-aux-${index}`;
  return `in-${index}`;
}

function outputPortHandleId(index: number, group: PortGroup = 'video'): string {
  if (group === 'monitoring') return `out-mon-${index}`;
  if (group === 'serial') return `out-ser-${index}`;
  if (group === 'aux') return `out-aux-${index}`;
  return `out-${index}`;
}

function groupFromLevel(level?: string | null): PortGroup {
  const lower = (level ?? '').trim().toLowerCase();
  if (lower === 'monitoring') return 'monitoring';
  if (lower === 'serial') return 'serial';
  if (lower === 'aux') return 'aux';
  return 'video';
}

function levelFromGroup(group: PortGroup): string {
  if (group === 'monitoring') return 'Monitoring';
  if (group === 'serial') return 'Serial';
  return 'Video';
}

function parsePortHandleId(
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

interface InputPortDisplay {
  index: number;
  label: string;
  group: PortGroup;
  handleId: string;
  tallyColor?: string;
  mediaType?: PortMediaType;
  mediaLabel?: string;
  hardwareStatus?: PortHardwareStatus;
  tracedSourceLabel?: string;
  labelMode?: PortLabelMode;
  isLostOrImpacted?: boolean;
  liveSignalName?: string | null;
}

interface OutputPortDisplay {
  index: number;
  label: string;
  group: PortGroup;
  handleId: string;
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

interface FlowNodeData extends Record<string, unknown> {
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

type AnyFlowNode = Node<FlowNodeData, 'device' | 'virtual' | 'group'>;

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

const SLUG_REGEX = /^[a-zA-Z0-9_-]{1,64}$/;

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
      if (alarm.severity === 'Critical') {
        criticalAlarms += 1;
      } else if (alarm.severity === 'Warning') {
        warningAlarms += 1;
      }
    } else if (alarm.state === 'Acked') {
      if (alarm.severity === 'Critical') {
        hasAckedCritical = true;
      } else if (alarm.severity === 'Warning') {
        warningAlarms += 1;
      }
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
  return { x: 80 + col * 360, y: 80 + row * 340 };
}

function formatEdgeDisplayLabel(edge: TopologyEdge): string | undefined {
  const parts: string[] = [];
  if (edge.label && edge.label.trim().length > 0) {
    parts.push(edge.label.trim());
  }
  const hasPorts =
    (edge.sourcePortIndex !== null && edge.sourcePortIndex !== undefined) ||
    (edge.targetPortIndex !== null && edge.targetPortIndex !== undefined);
  if (hasPorts) {
    const src =
      edge.sourcePortIndex !== null && edge.sourcePortIndex !== undefined
        ? `O${edge.sourcePortIndex}`
        : 'O*';
    const dst =
      edge.targetPortIndex !== null && edge.targetPortIndex !== undefined
        ? `I${edge.targetPortIndex}`
        : 'I*';
    parts.push(`${src}→${dst}`);
  }
  if (edge.signalType && edge.signalType !== 'Generic') {
    parts.push(getSignalTypeStyle(edge.signalType).label);
  }
  return parts.length > 0 ? parts.join(' · ') : undefined;
}

function formatPresenceTag(presence?: SignalPresence): string | null {
  switch (presence) {
    case 'Present':
      return 'LIVE';
    case 'Bars':
      return 'BARS';
    case 'Black':
      return 'BLACK';
    case 'LossOfSignal':
      return 'LOS';
    case 'Degraded':
      return 'DEG';
    default:
      return null;
  }
}

function buildFlowEdge(
  meta: TopologyEdge,
  availableHandlesByNode: Map<string, Set<string>>,
  options: { isImpacted: boolean; isTraced: boolean; isDimmed: boolean; essence?: SignalEssence | null },
): Edge {
  const sigStyle = getSignalTypeStyle(meta.signalType);
  const isLos = options.essence?.presence === 'LossOfSignal';
  const stroke =
    options.isImpacted || isLos ? '#f85149' : options.isTraced ? '#ffffff' : sigStyle.stroke;
  const strokeWidth = options.isTraced ? 3.2 : options.isImpacted || isLos ? 2.6 : 2;
  const opacity = options.isDimmed ? 0.2 : 1;

  const srcHandles = availableHandlesByNode.get(meta.sourceDeviceId);
  const dstHandles = availableHandlesByNode.get(meta.targetDeviceId);

  const edgeGroup = groupFromLevel(meta.level);
  const desiredSrc =
    meta.sourcePortIndex !== null && meta.sourcePortIndex !== undefined
      ? outputPortHandleId(meta.sourcePortIndex, edgeGroup)
      : DEV_OUT_HANDLE;
  const desiredDst =
    meta.targetPortIndex !== null && meta.targetPortIndex !== undefined
      ? inputPortHandleId(meta.targetPortIndex, edgeGroup === 'aux' ? 'aux' : 'video')
      : DEV_IN_HANDLE;

  const fallbackSrc =
    meta.sourcePortIndex !== null && meta.sourcePortIndex !== undefined
      ? outputPortHandleId(meta.sourcePortIndex, 'aux')
      : DEV_OUT_HANDLE;
  const fallbackDst =
    meta.targetPortIndex !== null && meta.targetPortIndex !== undefined
      ? inputPortHandleId(meta.targetPortIndex, 'aux')
      : DEV_IN_HANDLE;

  const sourceHandle = srcHandles?.has(desiredSrc)
    ? desiredSrc
    : srcHandles?.has(fallbackSrc)
      ? fallbackSrc
      : DEV_OUT_HANDLE;
  const targetHandle = dstHandles?.has(desiredDst)
    ? desiredDst
    : dstHandles?.has(fallbackDst)
      ? fallbackDst
      : DEV_IN_HANDLE;
  const baseLabel = formatEdgeDisplayLabel(meta);
  const presenceTag = formatPresenceTag(options.essence?.presence);
  const label = [baseLabel, presenceTag].filter(Boolean).join(' · ') || undefined;

  return {
    id: meta.id,
    source: meta.sourceDeviceId,
    target: meta.targetDeviceId,
    sourceHandle,
    targetHandle,
    type: 'smoothstep',
    animated: options.isTraced || options.isImpacted || isLos || meta.signalType !== 'Control',
    label,
    labelStyle: { fill: '#e6edf3', fontSize: 10, fontWeight: 600 },
    labelBgStyle: { fill: '#161b22', fillOpacity: 0.9 },
    labelBgPadding: [4, 2],
    labelBgBorderRadius: 4,
    style: {
      stroke,
      strokeWidth,
      strokeDasharray: options.isTraced ? undefined : sigStyle.strokeDasharray,
      opacity,
    },
    markerEnd: {
      type: MarkerType.ArrowClosed,
      color: stroke,
    },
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
    const routedByKey = new Map<string, { sourceIndex: number; isLocked: boolean; lockOwnership?: RouterLockOwnership }>();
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

    // Append auxiliary physical blueprint ports (Genlock, AC PSU, USB-C, Ethernet, or RS-422 if none live).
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

      if (bpPort.direction === 'Input') {
        inputDisplays.push({
          index: bpPort.index,
          label: bpPort.label,
          group: 'aux',
          handleId: inputPortHandleId(bpPort.index, 'aux'),
          mediaType: bpPort.mediaType,
          mediaLabel: formatPortMediaLabel(bpPort.mediaType) || undefined,
        });
      } else {
        outputDisplays.push({
          index: bpPort.index,
          label: bpPort.label,
          group: bpPort.mediaType === 'Rs422' ? 'serial' : 'aux',
          handleId: outputPortHandleId(bpPort.index, bpPort.mediaType === 'Rs422' ? 'serial' : 'aux'),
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
          const isAux =
            p.mediaType === 'Genlock' ||
            p.mediaType === 'Ptp' ||
            p.mediaType === 'AcPower' ||
            p.mediaType === 'EthernetControl';
          const group: PortGroup = isAux ? 'aux' : 'video';
          const resolved = !isAux ? getResolved('Input', 'Video', p.index) : undefined;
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
          const group: PortGroup =
            p.mediaType === 'Rs422' || p.mediaType === 'Rs232'
              ? 'serial'
              : p.mediaType === 'Genlock' ||
                  p.mediaType === 'Ptp' ||
                  p.mediaType === 'AcPower' ||
                  p.mediaType === 'UsbVideo' ||
                  p.mediaType === 'EthernetControl'
                ? 'aux'
                : 'video';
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

function formatSerialDirPill(dir?: SerialPortDirection): { text: string; cls: string } | null {
  if (dir === 'Control') return { text: 'CTRL', cls: 'port-dir-ctrl' };
  if (dir === 'Slave') return { text: 'SLV', cls: 'port-dir-slv' };
  if (dir === 'Auto') return { text: 'AUTO', cls: 'port-dir-auto' };
  return null;
}

const PORT_GROUP_META: { key: PortGroup; title: string }[] = [
  { key: 'video', title: 'Video SDI' },
  { key: 'monitoring', title: 'Monitoring OUT' },
  { key: 'serial', title: 'RS-422 Serial (DB9)' },
  { key: 'aux', title: 'Sync / Aux / Power' },
];

function DeviceFlowNodeComponent({ data, selected }: NodeProps<AnyFlowNode>) {
  const badgeClass =
    data.health === 'connected'
      ? 'badge-connected'
      : data.health === 'warning'
        ? 'badge-warning'
        : 'badge-critical';

  const classes = [
    'flow-node',
    'flow-node-device',
    `flow-node-${data.health}`,
    data.isRootCause ? 'flow-node-root-cause' : '',
    data.isImpacted ? 'flow-node-impacted' : '',
    data.isTraced ? 'flow-node-traced' : '',
    data.isDimmed ? 'flow-node-dimmed' : '',
    selected ? 'flow-node-selected' : '',
  ]
    .filter(Boolean)
    .join(' ');

  const hasAnyPorts = data.inputPorts.length > 0 || data.outputPorts.length > 0;
  const showBankBar = data.totalPortCount >= LARGE_NODE_PORT_THRESHOLD;

  return (
    <div className={classes}>
      <div className="flow-node-header-wrap">
        <Handle
          type="target"
          position={Position.Left}
          id={DEV_IN_HANDLE}
          className="flow-handle flow-handle-device"
          title="Device-level input (Power / Control / Generic)"
        />
        <div className="flow-node-header">
          <span className={`flow-status-dot flow-status-${data.health}`} />
          <span className="flow-node-title">{data.name}</span>
        </div>
        <div className="flow-node-meta mono">
          <span>{data.deviceId}</span>
          {data.protocol && (
            <>
              <span>·</span>
              <span>{data.protocol}</span>
            </>
          )}
        </div>
        {data.endpoint && <div className="flow-node-endpoint mono muted">{data.endpoint}</div>}

        {(data.activeRoutesCount > 0 ||
          data.lockedRoutesCount > 0 ||
          data.takeMode ||
          data.tallyStates.length > 0 ||
          data.kpis.length > 0) && (
          <div className="flow-node-overlay">
            {data.activeRoutesCount > 0 && (
              <span className="overlay-chip">
                {data.activeRoutesCount} xpt
                {data.lockedRoutesCount > 0 ? ` · ${data.lockedRoutesCount}🔒` : ''}
              </span>
            )}
            {data.takeMode && <span className="overlay-chip">Take Mode: ON</span>}
            {data.tallyStates.length > 0 && (
              <span className="overlay-chip tally-leds" title="Active tally states">
                {data.tallyStates.slice(0, 8).map((state, idx) => (
                  <span key={idx} className={`tally-led tally-led-${state.toLowerCase()}`} />
                ))}
              </span>
            )}
            {data.kpis.map((kpi) => (
              <span key={kpi.label} className="overlay-chip mono">
                {kpi.label}: {kpi.value}
              </span>
            ))}
          </div>
        )}

        <div className="flow-node-footer">
          {data.connectionState && (
            <span className={`badge ${badgeClass}`}>{data.connectionState}</span>
          )}
          {data.activeAlarms > 0 && (
            <span
              className={`badge ${data.criticalAlarms > 0 ? 'badge-critical' : 'badge-warning'}`}
            >
              {data.activeAlarms} alarm{data.activeAlarms === 1 ? '' : 's'}
            </span>
          )}
          {data.isRootCause && <span className="badge badge-critical">Root Cause</span>}
          {!data.isRootCause && data.isImpacted && (
            <span className="badge badge-warning">Upstream Fault</span>
          )}
        </div>
        <Handle
          type="source"
          position={Position.Right}
          id={DEV_OUT_HANDLE}
          className="flow-handle flow-handle-device"
          title="Device-level output (Power / Control / Generic)"
        />
      </div>

      {showBankBar && data.onChangePortFilter && (
        <div className="flow-bank-bar">
          <button
            type="button"
            className={`flow-bank-btn nodrag nopan ${data.activePortFilter === 'all' ? 'flow-bank-btn-active' : ''}`}
            onClick={(e) => {
              e.stopPropagation();
              data.onChangePortFilter?.(data.deviceId, 'all');
            }}
          >
            All ({data.totalPortCount})
          </button>
          <button
            type="button"
            className={`flow-bank-btn nodrag nopan ${data.activePortFilter === 'connected' ? 'flow-bank-btn-active' : ''}`}
            onClick={(e) => {
              e.stopPropagation();
              data.onChangePortFilter?.(data.deviceId, 'connected');
            }}
          >
            Connected
          </button>
          {Array.from({ length: data.videoBankCount }, (_, bankIdx) => {
            const key = `bank-${bankIdx}`;
            const start = bankIdx * BANK_SIZE + 1;
            const end = (bankIdx + 1) * BANK_SIZE;
            return (
              <button
                key={key}
                type="button"
                className={`flow-bank-btn nodrag nopan ${data.activePortFilter === key ? 'flow-bank-btn-active' : ''}`}
                onClick={(e) => {
                  e.stopPropagation();
                  data.onChangePortFilter?.(data.deviceId, key);
                }}
              >
                {start}–{end}
              </button>
            );
          })}
        </div>
      )}

      {hasAnyPorts && (
        <div className="flow-ports-section">
          <div className="flow-ports-heading">
            <span>IN ({data.inputPorts.length})</span>
            <span>OUT ({data.outputPorts.length})</span>
          </div>
          {PORT_GROUP_META.map(({ key: groupKey, title }) => {
            const groupInputs = data.inputPorts.filter((p) => p.group === groupKey);
            const groupOutputs = data.outputPorts.filter((p) => p.group === groupKey);
            const groupRowCount = Math.max(groupInputs.length, groupOutputs.length);
            if (groupRowCount === 0) return null;

            return (
              <div key={groupKey} className="flow-port-group">
                <div className="flow-port-group-title">{title}</div>
                {Array.from({ length: groupRowCount }, (_, idx) => {
                  const inPort = groupInputs[idx];
                  const outPort = groupOutputs[idx];
                  const inHw = formatPortConnectorPill(inPort?.hardwareStatus, inPort?.mediaType);
                  const outHw = formatPortConnectorPill(outPort?.hardwareStatus, outPort?.mediaType);
                  const outDir = formatSerialDirPill(outPort?.serialDirection);
                  const isOwnedLock = outPort?.lockOwnership === 'Owned';
                  const isOtherLock = outPort?.lockOwnership === 'LockedByOther' || (outPort?.isLocked && !isOwnedLock);

                  return (
                    <div key={`${groupKey}-${idx}`} className="flow-port-row">
                      <div
                        className={`flow-port-cell flow-port-cell-in ${inPort ? '' : 'flow-port-empty'}`}
                        title={
                          inPort
                            ? `Input ${inPort.index}: ${inPort.label}${inPort.hardwareStatus ? ` [${inPort.hardwareStatus}]` : ''}`
                            : undefined
                        }
                        onClick={
                          inPort && data.onPortClick && inPort.group === 'video'
                            ? (e) => {
                                e.stopPropagation();
                                data.onPortClick?.(data.deviceId, inPort.index, false);
                              }
                            : undefined
                        }
                        onMouseEnter={
                          inPort && data.onPortHoverStart
                            ? (e) =>
                                data.onPortHoverStart?.(
                                  {
                                    nodeId: data.deviceId,
                                    portIndex: inPort.index,
                                    direction: 'in',
                                    level: levelFromGroup(inPort.group),
                                  },
                                  { x: e.clientX, y: e.clientY },
                                )
                            : undefined
                        }
                        onMouseLeave={
                          inPort && data.onPortHoverEnd ? () => data.onPortHoverEnd?.() : undefined
                        }
                        onContextMenu={
                          inPort && data.onPortContextMenu
                            ? (e) => {
                                e.preventDefault();
                                e.stopPropagation();
                                data.onPortContextMenu?.(e, {
                                  deviceId: data.deviceId,
                                  portIndex: inPort.index,
                                  portLabel: inPort.label,
                                  direction: 'Input',
                                  group: inPort.group,
                                  portLabelMode: inPort.labelMode,
                                  isLocked: false,
                                });
                              }
                            : undefined
                        }
                      >
                        {inPort && (
                          <>
                            <Handle
                              type="target"
                              position={Position.Left}
                              id={inPort.handleId}
                              className="flow-handle flow-handle-port flow-handle-in"
                            />
                            <span className="flow-port-index mono">{inPort.index}</span>
                            {inPort.tallyColor && (
                              <span
                                className={`tally-led tally-led-${inPort.tallyColor.toLowerCase()}`}
                              />
                            )}
                            <span className="flow-port-label">{inPort.label}</span>
                            {(inPort.group === 'video' || inPort.group === 'monitoring') &&
                              (inPort.isLostOrImpacted ? (
                                <span className="flow-port-los-tag" title="Sin señal o impacto aguas arriba">
                                  Sin señal
                                </span>
                              ) : inPort.liveSignalName ? (
                                <span
                                  className="flow-port-traced-tag"
                                  title={`Señal entrante: ${inPort.liveSignalName}`}
                                >
                                  ← {inPort.liveSignalName}
                                </span>
                              ) : (
                                <span className="flow-port-nosig-tag" title="Nada conectado">
                                  Sin señal
                                </span>
                              ))}
                            {inHw && (
                              <span className={`port-hw-pill ${inHw.cls}`} title={inHw.title}>
                                {inHw.text}
                              </span>
                            )}
                            {inPort.mediaLabel && (
                              <span className="port-media-tag">{inPort.mediaLabel}</span>
                            )}
                          </>
                        )}
                      </div>

                      <div
                        className={`flow-port-cell flow-port-cell-out ${outPort ? '' : 'flow-port-empty'}`}
                        title={
                          outPort
                            ? `Output ${outPort.index}: ${outPort.label}${
                                outPort.routedSourceLabel ? ` ← ${outPort.routedSourceLabel}` : ''
                              }${outPort.hardwareStatus ? ` [${outPort.hardwareStatus}]` : ''}${
                                outPort.isLocked ? ` (${isOwnedLock ? 'Owned Lock O' : 'Locked L'})` : ''
                              }`
                            : undefined
                        }
                        onClick={
                          outPort && data.onPortClick && outPort.group === 'video'
                            ? (e) => {
                                e.stopPropagation();
                                data.onPortClick?.(data.deviceId, outPort.index, true);
                              }
                            : undefined
                        }
                        onMouseEnter={
                          outPort && data.onPortHoverStart
                            ? (e) =>
                                data.onPortHoverStart?.(
                                  {
                                    nodeId: data.deviceId,
                                    portIndex: outPort.index,
                                    direction: 'out',
                                    level: levelFromGroup(outPort.group),
                                  },
                                  { x: e.clientX, y: e.clientY },
                                )
                            : undefined
                        }
                        onMouseLeave={
                          outPort && data.onPortHoverEnd ? () => data.onPortHoverEnd?.() : undefined
                        }
                        onContextMenu={
                          outPort && data.onPortContextMenu
                            ? (e) => {
                                e.preventDefault();
                                e.stopPropagation();
                                data.onPortContextMenu?.(e, {
                                  deviceId: data.deviceId,
                                  portIndex: outPort.index,
                                  portLabel: outPort.label,
                                  direction: 'Output',
                                  group: outPort.group,
                                  portLabelMode: outPort.labelMode,
                                  isLocked: Boolean(outPort.isLocked),
                                  lockOwnership: outPort.lockOwnership,
                                });
                              }
                            : undefined
                        }
                      >
                        {outPort && (
                          <>
                            {isOwnedLock && (
                              <span className="flow-port-lock-owned" title="Owned by this client (O)">
                                O
                              </span>
                            )}
                            {isOtherLock && (
                              <span className="flow-port-lock-other" title="Locked by another client (L)">
                                L
                              </span>
                            )}
                            {outDir && (
                              <span className={`port-dir-pill ${outDir.cls}`}>{outDir.text}</span>
                            )}
                            {outHw && (
                              <span className={`port-hw-pill ${outHw.cls}`} title={outHw.title}>
                                {outHw.text}
                              </span>
                            )}
                            {outPort.mediaLabel && (
                              <span className="port-media-tag">{outPort.mediaLabel}</span>
                            )}
                            {(outPort.group === 'video' || outPort.group === 'monitoring') &&
                              (outPort.isLostOrImpacted ? (
                                <span className="flow-port-los-tag" title="Sin señal o impacto aguas arriba">
                                  Sin señal
                                </span>
                              ) : outPort.liveSignalName ? (
                                <span
                                  className="flow-port-traced-tag"
                                  title={
                                    outPort.isSignalOrigin
                                      ? `Fuente de señal: ${outPort.liveSignalName}`
                                      : `Señal saliente: ${outPort.liveSignalName}`
                                  }
                                >
                                  {outPort.isSignalOrigin ? '●' : '→'} {outPort.liveSignalName}
                                </span>
                              ) : (
                                <span className="flow-port-nosig-tag" title="Sin señal conectada">
                                  Sin señal
                                </span>
                              ))}
                            <span className="flow-port-label">{outPort.label}</span>
                            <span className="flow-port-index mono">{outPort.index}</span>
                            <Handle
                              type="source"
                              position={Position.Right}
                              id={outPort.handleId}
                              className="flow-handle flow-handle-port flow-handle-out"
                            />
                          </>
                        )}
                      </div>
                    </div>
                  );
                })}
              </div>
            );
          })}
        </div>
      )}
    </div>
  );
}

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

function GroupFlowNodeComponent({ data, selected }: NodeProps<AnyFlowNode>) {
  return (
    <div
      className={['flow-node-group', selected ? 'flow-node-selected' : '']
        .filter(Boolean)
        .join(' ')}
    >
      <div className="flow-group-header">
        <span>{data.name}</span>
        {data.subtitle && <span className="muted"> · {data.subtitle}</span>}
      </div>
    </div>
  );
}

// Keep nodeTypes at module scope to prevent React Flow from remounting nodes on live updates.
const NODE_TYPES = {
  device: DeviceFlowNodeComponent,
  virtual: VirtualFlowNodeComponent,
  group: GroupFlowNodeComponent,
};

function resolveNodeType(kind?: TopologyNodeKind): 'device' | 'virtual' | 'group' {
  if (kind === 'VirtualSource' || kind === 'VirtualDestination') return 'virtual';
  if (kind === 'Group') return 'group';
  return 'device';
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
  const updateNodeInternals = useUpdateNodeInternals();
  const [nodes, setNodes, onNodesChange] = useNodesState<AnyFlowNode>([]);
  const [edges, setEdges, onEdgesChange] = useEdgesState<Edge>([]);

  const [topologies, setTopologies] = useState<TopologySummary[]>([]);
  const [activeTopologyId, setActiveTopologyId] = useState('default');
  const [activeTopologyName, setActiveTopologyName] = useState('Default');
  const [activeTopologyDescription, setActiveTopologyDescription] = useState<string | null>(null);

  const [virtualNodes, setVirtualNodes] = useState<TopologyNodePosition[]>([]);
  const [edgeMetas, setEdgeMetas] = useState<TopologyEdge[]>([]);

  const [loaded, setLoaded] = useState(false);
  const [dirty, setDirty] = useState(false);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [lastSavedAt, setLastSavedAt] = useState<string | null>(null);
  const [externalUpdatePending, setExternalUpdatePending] = useState(false);

  const [selectedNodeId, setSelectedNodeId] = useState<string | null>(null);
  const [selectedEdgeId, setSelectedEdgeId] = useState<string | null>(null);
  const [inspectorOpen, setInspectorOpen] = useState(true);
  const [showImpact, setShowImpact] = useState(true);
  const [traceMode, setTraceMode] = useState(false);
  const [traceTarget, setTraceTarget] = useState<TraceTarget | null>(null);
  const [catalog, setCatalog] = useState<DeviceBlueprint[]>([]);
  const [deviceConfigs, setDeviceConfigs] = useState<DeviceConfiguration[]>([]);
  const [linkValidation, setLinkValidation] = useState<PortCompatibilityResult | null>(null);
  const [edgeSignals, setEdgeSignals] = useState<Record<string, SignalEssence | null>>({});
  const [probeResult, setProbeResult] = useState<SignalProbeResult | null>(null);
  const [portFilterByDevice, setPortFilterByDevice] = useState<Record<string, string>>({});
  const [isDraggingNode, setIsDraggingNode] = useState(false);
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
  const fileInputRef = useRef<HTMLInputElement | null>(null);
  const lastSeqRef = useRef(topologyUpdateSeq);
  const traceModeRef = useRef(traceMode);
  traceModeRef.current = traceMode;

  const canEdit = !kioskMode && (!authStatus?.authEnabled || authStatus.role === 'Admin');
  const canOperate =
    !kioskMode &&
    (!authStatus?.authEnabled || authStatus.role === 'Operator' || authStatus.role === 'Admin');

  const portHover = usePortTelemetryHover({
    topologyId: activeTopologyId,
    disabled: kioskMode || isDraggingNode || Boolean(contextMenu),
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

  const devicesById = useMemo(() => new Map(devices.map((d) => [d.id, d])), [devices]);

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
      window.requestAnimationFrame(() => {
        updateNodeInternals([deviceId]);
      });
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
      if (edge.sourcePortIndex !== null && edge.sourcePortIndex !== undefined) {
        add(edge.sourceDeviceId, outputPortHandleId(edge.sourcePortIndex, grp));
        add(edge.sourceDeviceId, outputPortHandleId(edge.sourcePortIndex, 'aux'));
      }
      if (edge.targetPortIndex !== null && edge.targetPortIndex !== undefined) {
        add(edge.targetDeviceId, inputPortHandleId(edge.targetPortIndex, grp === 'aux' ? 'aux' : 'video'));
        add(edge.targetDeviceId, inputPortHandleId(edge.targetPortIndex, 'aux'));
      }
    }
    return map;
  }, [edgeMetas]);

  const allNodePositions: TopologyNodePosition[] = useMemo(() => {
    const devPositions: TopologyNodePosition[] = devices.map((d, index) => {
      const pos = savedPositionsRef.current.get(d.id) ?? defaultGridPosition(index);
      return {
        deviceId: d.id,
        x: pos.x,
        y: pos.y,
        kind: 'Device',
        label: d.name,
      };
    });
    return [...devPositions, ...virtualNodes];
  }, [devices, virtualNodes]);

  const liveImpact = useMemo(
    () => computeFaultImpact(allNodePositions, edgeMetas, devices, alarms, crosspointsByDevice),
    [allNodePositions, edgeMetas, devices, alarms, crosspointsByDevice],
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
      devicesById: new Map(devices.map((d) => [d.id, d])),
      virtualNodesById: new Map(virtualNodes.map((v) => [v.deviceId, v])),
      signalEssencesByDevice,
      resolvedPortLabelsByDevice,
      rootCauseNodeIds: liveImpact.rootCauseNodeIds,
      impactedNodeIds: liveImpact.impactedNodeIds,
      impactedEdgeIds: liveImpact.impactedEdgeIds,
    };

    for (const device of devices) {
      const raw = buildDevicePorts(
        device,
        portsByDevice,
        crosspointsByDevice,
        talliesByDevice,
        blueprintsByDeviceId.get(device.id),
        routerConfigsByDevice[device.id] ?? null,
        resolvedPortLabelsByDevice?.[device.id],
      );
      const enrichedInputs: InputPortDisplay[] = raw.inputPorts.map((p) => {
        if (p.group !== 'video' && p.group !== 'monitoring') return p;
        const sig = resolveLivePortSignal(
          liveSignalCtx,
          device.id,
          'Input',
          levelFromGroup(p.group),
          p.index,
        );
        return {
          ...p,
          liveSignalName: sig.signalName,
          isLostOrImpacted: sig.isLos,
        };
      });
      const enrichedOutputs: OutputPortDisplay[] = raw.outputPorts.map((p) => {
        if (p.group !== 'video' && p.group !== 'monitoring') return p;
        const sig = resolveLivePortSignal(
          liveSignalCtx,
          device.id,
          'Output',
          levelFromGroup(p.group),
          p.index,
        );
        return {
          ...p,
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

      const connected = connectedHandlesByNode.get(device.id) ?? new Set<string>();
      const matchesFilter = (port: { index: number; group: PortGroup; handleId: string }) => {
        if (connected.has(port.handleId)) return true;
        if (totalPortCount < LARGE_NODE_PORT_THRESHOLD || activePortFilter === 'all') return true;
        if (activePortFilter === 'connected') return false;
        if (activePortFilter.startsWith('bank-')) {
          if (port.group !== 'video') return true;
          const bankIdx = Number(activePortFilter.slice(5));
          const start = bankIdx * BANK_SIZE;
          const end = start + BANK_SIZE;
          return port.index >= start && port.index < end;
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
    devices,
    virtualNodes,
    edgeMetas,
    portsByDevice,
    crosspointsByDevice,
    talliesByDevice,
    blueprintsByDeviceId,
    routerConfigsByDevice,
    resolvedPortLabelsByDevice,
    signalEssencesByDevice,
    liveImpact,
    portFilterByDevice,
    connectedHandlesByNode,
  ]);

  const availableHandlesByNode = useMemo(() => {
    const map = new Map<string, Set<string>>();
    for (const device of devices) {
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
      if (v.kind === 'VirtualSource') set.add(DEV_OUT_HANDLE);
      else if (v.kind === 'VirtualDestination') set.add(DEV_IN_HANDLE);
      map.set(v.deviceId, set);
    }
    return map;
  }, [devices, portsDisplayByDevice, virtualNodes]);

  const handleSignature = useMemo(
    () =>
      devices
        .map((d) => {
          const p = portsDisplayByDevice.get(d.id);
          return `${d.id}[${p?.activePortFilter ?? 'all'}]:${
            p?.inputPorts.map((x) => x.handleId).join(',') ?? ''
          }|${p?.outputPorts.map((x) => x.handleId).join(',') ?? ''}`;
        })
        .join(';'),
    [devices, portsDisplayByDevice],
  );

  // Notify React Flow whenever per-port handles are added/removed so wires snap accurately.
  useEffect(() => {
    if (!loaded || devices.length === 0) return;
    const raf = window.requestAnimationFrame(() => {
      updateNodeInternals(devices.map((d) => d.id));
    });
    return () => window.cancelAnimationFrame(raf);
  }, [handleSignature, loaded, devices, updateNodeInternals]);

  const applyLayoutData = useCallback((layout: TopologyLayout) => {
    const posMap = new Map<string, { x: number; y: number }>();
    const nonDevice: TopologyNodePosition[] = [];

    for (const n of layout.nodes) {
      posMap.set(n.deviceId, { x: n.x, y: n.y });
      if ((n.kind ?? 'Device') !== 'Device') {
        nonDevice.push({
          ...n,
          kind: n.kind ?? 'VirtualSource',
        });
      }
    }

    savedPositionsRef.current = posMap;
    setVirtualNodes(nonDevice);
    setEdgeMetas(
      layout.edges.map((e) => ({
        ...e,
        signalType: e.signalType ?? 'Generic',
      })),
    );
    setActiveTopologyName(layout.name ?? layout.id ?? 'Default');
    setActiveTopologyDescription(layout.description ?? null);
    if (layout.updatedAt && new Date(layout.updatedAt).getFullYear() > 1970) {
      setLastSavedAt(layout.updatedAt);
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

  const loadTopology = useCallback(
    async (topologyId: string) => {
      setError(null);
      try {
        const layout = await apiClient.getTopologyById(topologyId);
        applyLayoutData(layout);
        setActiveTopologyId(topologyId);
        setSelectedNodeId(null);
        setSelectedEdgeId(null);
        setTraceTarget(null);
        setLoaded(true);
        void onHydrateLiveState(topologyId);
      } catch (err) {
        setError(err instanceof Error ? err.message : String(err));
        setLoaded(true);
      }
    },
    [applyLayoutData],
  );

  // Initial load of topology list, active layout, catalog metadata, and live signal state.
  useEffect(() => {
    void loadTopologyList();
    void loadTopology('default');
    void onHydrateLiveState();
    void apiClient.getCatalog().then(setCatalog).catch(() => {});
    void apiClient.getDeviceConfigs().then(setDeviceConfigs).catch(() => {});
  }, [loadTopologyList, loadTopology, onHydrateLiveState]);

  // Refresh device configs when Manage Devices adds/edits/deletes devices.
  useEffect(() => {
    void apiClient.getDeviceConfigs().then(setDeviceConfigs).catch(() => {});
  }, [devices.length, signalEssenceSeq]);

  // Real-time SignalR sync when another client saves/deletes a topology.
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

  const nodeLabelsById = useMemo(() => {
    const map = new Map<string, string>();
    for (const d of devices) {
      map.set(d.id, d.name);
    }
    for (const v of virtualNodes) {
      map.set(v.deviceId, v.label || v.deviceId);
    }
    return map;
  }, [devices, virtualNodes]);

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

  // Sync live devices, virtual nodes, per-port handles, alarms, overlays, fault impact, and trace into React Flow nodes.
  useEffect(() => {
    if (!loaded) return;

    setNodes((currentNodes) => {
      const currentPosMap = new Map<string, { x: number; y: number }>();
      for (const node of currentNodes) {
        currentPosMap.set(node.id, node.position);
      }

      const deviceNodes: AnyFlowNode[] = devices.map((device, index) => {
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

        const isTraced = activeTrace ? activeTrace.nodeIds.has(device.id) : false;
        const isDimmed = activeTrace ? !isTraced : false;

        return {
          id: device.id,
          type: 'device',
          position,
          data: {
            deviceId: device.id,
            kind: 'Device',
            name: device.name,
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
            onPortClick: handlePortClick,
            onPortHoverStart: kioskMode ? undefined : portHover.onPortHoverStart,
            onPortHoverEnd: kioskMode ? undefined : portHover.onPortHoverEnd,
            onChangePortFilter: handleChangePortFilter,
            onPortContextMenu: kioskMode
              ? undefined
              : (e, info) => {
                  const level =
                    info.group === 'monitoring'
                      ? 'Monitoring'
                      : info.group === 'serial'
                        ? 'Serial'
                        : 'Video';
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
          defaultGridPosition(devices.length + idx);

        const kind = v.kind ?? 'VirtualSource';
        const isTraced = activeTrace ? activeTrace.nodeIds.has(v.deviceId) : false;
        const isDimmed = activeTrace ? kind !== 'Group' && !isTraced : false;

        return {
          id: v.deviceId,
          type: resolveNodeType(kind),
          position,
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
    devices,
    virtualNodes,
    alarmsByDevice,
    crosspointsByDevice,
    talliesByDevice,
    parametersByDevice,
    routerConfigsByDevice,
    portsDisplayByDevice,
    faultImpact,
    activeTrace,
    handlePortClick,
    handleChangePortFilter,
    setNodes,
  ]);

  // Refresh live signal essence map for all signal edges.
  useEffect(() => {
    if (!loaded) return;
    let cancelled = false;
    void apiClient
      .getTopologySignals(activeTopologyId)
      .then((map) => {
        if (!cancelled) setEdgeSignals(map);
      })
      .catch(() => {
        // Keep previous map on transient errors.
      });
    return () => {
      cancelled = true;
    };
  }, [loaded, activeTopologyId, signalEssenceSeq, crosspointsByDevice, alarms]);

  // Sync typed edges snapped to exact per-port handles with impact, essence & trace styling.
  useEffect(() => {
    setEdges(
      edgeMetas.map((meta) => {
        const isTraced = activeTrace ? activeTrace.edgeIds.has(meta.id) : false;
        const isDimmed = activeTrace ? !isTraced : false;
        return buildFlowEdge(meta, availableHandlesByNode, {
          isImpacted: faultImpact.impactedEdgeIds.has(meta.id),
          isTraced,
          isDimmed,
          essence: edgeSignals[meta.id] ?? null,
        });
      }),
    );
  }, [edgeMetas, availableHandlesByNode, faultImpact, activeTrace, edgeSignals, setEdges]);

  const buildPersistPayload = useCallback(() => {
    const virtualById = new Map(virtualNodes.map((v) => [v.deviceId, v]));
    const payloadNodes: TopologyNodePosition[] = nodes.map((node) => {
      const virtual = virtualById.get(node.id);
      return {
        deviceId: node.id,
        x: Math.round(node.position.x * 100) / 100,
        y: Math.round(node.position.y * 100) / 100,
        kind: virtual?.kind ?? 'Device',
        label: virtual ? virtual.label ?? node.data.name : null,
        subtitle: virtual?.subtitle ?? null,
        groupId: virtual?.groupId ?? null,
      };
    });

    return {
      name: activeTopologyName,
      description: activeTopologyDescription,
      nodes: payloadNodes,
      edges: edgeMetas,
    };
  }, [nodes, virtualNodes, edgeMetas, activeTopologyName, activeTopologyDescription]);

  const handleSave = async () => {
    if (!canEdit) return;
    setSaving(true);
    setError(null);
    try {
      const payload = buildPersistPayload();
      const saved = await apiClient.saveTopologyById(activeTopologyId, payload);
      applyLayoutData(saved);
      await loadTopologyList();
      void onHydrateLiveState(activeTopologyId);
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setSaving(false);
    }
  };

  const handleCreateView = async () => {
    if (!canEdit) return;
    const rawId = window.prompt('New topology view ID (letters, numbers, - or _):', 'studio-b');
    if (!rawId) return;
    const id = rawId.trim();
    if (!SLUG_REGEX.test(id)) {
      setError('View ID must contain only letters, numbers, hyphens, or underscores (1-64 chars).');
      return;
    }
    const name = window.prompt('Display name for this view:', id)?.trim() || id;
    setError(null);
    try {
      const saved = await apiClient.saveTopologyById(id, {
        name,
        nodes: [],
        edges: [],
      });
      await loadTopologyList();
      setActiveTopologyId(saved.id ?? id);
      applyLayoutData(saved);
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    }
  };

  const handleDeleteView = async () => {
    if (!canEdit || activeTopologyId === 'default') return;
    if (!window.confirm(`Delete topology view '${activeTopologyName}'?`)) return;
    setError(null);
    try {
      await apiClient.deleteTopology(activeTopologyId);
      await loadTopologyList();
      await loadTopology('default');
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    }
  };

  const handleAddVirtualNode = (kind: TopologyNodeKind) => {
    if (!canEdit) return;
    const prefix =
      kind === 'VirtualSource' ? 'src' : kind === 'VirtualDestination' ? 'dst' : 'grp';
    const labelDefault =
      kind === 'VirtualSource'
        ? `CAM ${virtualNodes.length + 1}`
        : kind === 'VirtualDestination'
          ? `TX ${virtualNodes.length + 1}`
          : `Zone ${virtualNodes.length + 1}`;
    const label = window.prompt(`Label for new ${kind}:`, labelDefault)?.trim();
    if (!label) return;
    const id = `${prefix}-${Date.now().toString(36)}`;
    const pos = {
      x: 80 + (virtualNodes.length % 4) * 260,
      y: 40 + Math.floor(virtualNodes.length / 4) * 140,
    };
    savedPositionsRef.current.set(id, pos);
    setVirtualNodes((prev) => [...prev, { deviceId: id, x: pos.x, y: pos.y, kind, label }]);
    setSelectedNodeId(id);
    setSelectedEdgeId(null);
    setDirty(true);
  };

  const handleAutoLayout = () => {
    if (!canEdit) return;
    const nodeHeights = new Map<string, number>();
    for (const node of nodes) {
      if (node.data.kind === 'Device') {
        let visibleRows = 0;
        let visibleGroups = 0;
        for (const { key } of PORT_GROUP_META) {
          const gi = node.data.inputPorts.filter((p) => p.group === key).length;
          const go = node.data.outputPorts.filter((p) => p.group === key).length;
          if (gi > 0 || go > 0) {
            visibleGroups += 1;
            visibleRows += Math.max(gi, go);
          }
        }
        const bankBarHeight = node.data.totalPortCount >= LARGE_NODE_PORT_THRESHOLD ? 34 : 0;
        nodeHeights.set(
          node.id,
          visibleRows > 0 ? 140 + bankBarHeight + visibleGroups * 22 + visibleRows * 24 : 135,
        );
      } else if (node.data.kind === 'VirtualSource' || node.data.kind === 'VirtualDestination') {
        nodeHeights.set(node.id, 95);
      }
    }

    const positions = computeHierarchicalLayout(
      nodes.map((n) => ({
        deviceId: n.id,
        x: n.position.x,
        y: n.position.y,
        kind: n.data.kind,
        label: n.data.name,
      })),
      edgeMetas,
      nodeHeights,
    );

    setNodes((current) =>
      current.map((node) => {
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
    if (traceTarget?.kind === 'edge' && traceTarget.edgeId === edgeId) {
      setTraceTarget(null);
    }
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
    const payload = {
      id: activeTopologyId,
      ...buildPersistPayload(),
    };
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
      });
      setDirty(true);
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    }
  };

  const selectedNodePosition: TopologyNodePosition | null = useMemo(() => {
    if (!selectedNodeId) return null;
    const virtual = virtualNodes.find((v) => v.deviceId === selectedNodeId);
    if (virtual) return virtual;
    const dev = devicesById.get(selectedNodeId);
    if (!dev) return null;
    const flowNode = nodes.find((n) => n.id === selectedNodeId);
    return {
      deviceId: dev.id,
      x: flowNode?.position.x ?? 0,
      y: flowNode?.position.y ?? 0,
      kind: 'Device',
      label: dev.name,
    };
  }, [selectedNodeId, virtualNodes, devicesById, nodes]);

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
        ? srcBp?.ports?.find(
            (p) => p.direction === 'Output' && p.index === selectedEdgeMeta.sourcePortIndex,
          )
        : undefined;
    const dstPort =
      selectedEdgeMeta.targetPortIndex !== null && selectedEdgeMeta.targetPortIndex !== undefined
        ? dstBp?.ports?.find(
            (p) => p.direction === 'Input' && p.index === selectedEdgeMeta.targetPortIndex,
          )
        : undefined;

    const localResult = validatePortMediaLocal(srcPort, dstPort);
    setLinkValidation(localResult);

    if (!srcBp?.id && !dstBp?.id) {
      return;
    }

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
        if (!cancelled) {
          setLinkValidation(res);
        }
      })
      .catch(() => {
        // Keep immediate local validation result.
      });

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
            {!canEdit && <span className="badge badge-info">{kioskMode ? 'Kiosk' : 'Read-Only'}</span>}
          </div>
          {!kioskMode && (
          <p className="panel-subtitle">
            Wire individual input/output ports, trace multi-hop paths, inspect fault impact, and
            persist multi-view layouts.
            {lastSavedAt ? ` Saved ${new Date(lastSavedAt).toLocaleTimeString()}.` : ''}
          </p>
          )}
        </div>

        <div className="topology-toolbar">
          <select
            aria-label="Active topology view"
            value={activeTopologyId}
            onChange={(e) => {
              const nextId = e.target.value;
              if (dirty && !window.confirm('Discard unsaved layout changes?')) {
                return;
              }
              void loadTopology(nextId);
            }}
          >
            {topologies.length === 0 ? (
              <option value="default">Default</option>
            ) : (
              topologies.map((t) => (
                <option key={t.id} value={t.id}>
                  {t.name} ({t.nodeCount}n / {t.edgeCount}e)
                </option>
              ))
            )}
          </select>

          {canEdit && (
            <>
              <button
                type="button"
                className="btn btn-secondary btn-sm"
                onClick={() => void handleCreateView()}
              >
                + View
              </button>
              {activeTopologyId !== 'default' && (
                <button
                  type="button"
                  className="btn btn-secondary btn-sm"
                  onClick={() => void handleDeleteView()}
                >
                  Delete View
                </button>
              )}
              <button
                type="button"
                className="btn btn-secondary btn-sm"
                onClick={() => handleAddVirtualNode('VirtualSource')}
              >
                + Src
              </button>
              <button
                type="button"
                className="btn btn-secondary btn-sm"
                onClick={() => handleAddVirtualNode('VirtualDestination')}
              >
                + Dst
              </button>
              <button
                type="button"
                className="btn btn-secondary btn-sm"
                onClick={() => handleAddVirtualNode('Group')}
              >
                + Group
              </button>
            </>
          )}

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
            <button
              type="button"
              className="btn btn-secondary btn-sm"
              onClick={() => setTraceTarget(null)}
            >
              Clear Trace
            </button>
          )}

          {canEdit && (
            <button
              type="button"
              className="btn btn-secondary btn-sm"
              onClick={handleAutoLayout}
              disabled={nodes.length === 0}
            >
              Auto Layout (L→R)
            </button>
          )}

          <button type="button" className="btn btn-secondary btn-sm" onClick={handleExportJson}>
            Export
          </button>

          {canEdit && (
            <>
              <button
                type="button"
                className="btn btn-secondary btn-sm"
                onClick={() => fileInputRef.current?.click()}
              >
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
            <button
              type="button"
              className={`btn btn-sm ${dirty ? 'btn-primary' : 'btn-secondary'}`}
              onClick={() => void handleSave()}
              disabled={saving || !loaded}
            >
              {saving ? 'Saving…' : dirty ? 'Save Layout *' : 'Save Layout'}
            </button>
          )}
        </div>
      </div>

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

      <div className="topology-workspace">
        <div className="topology-canvas">
          <ReactFlow
            nodes={nodes}
            edges={edges}
            nodeTypes={NODE_TYPES}
            nodesDraggable={canEdit}
            nodesConnectable={canEdit}
            elementsSelectable
            onNodesChange={onNodesChange}
            onEdgesChange={onEdgesChange}
            onNodeDragStart={() => {
              setIsDraggingNode(true);
              portHover.dismiss();
            }}
            onNodeDragStop={() => {
              setIsDraggingNode(false);
              if (canEdit) setDirty(true);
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
              const parsedSrc = parsePortHandleId(connection.sourceHandle);
              const parsedDst = parsePortHandleId(connection.targetHandle);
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

              const edgeLevel = parsedSrc
                ? levelFromGroup(parsedSrc.group)
                : parsedDst
                  ? levelFromGroup(parsedDst.group)
                  : 'Video';

              const newMeta: TopologyEdge = {
                id: `edge-${connection.source}-${srcPortIndex ?? 'd'}-${connection.target}-${
                  dstPortIndex ?? 'd'
                }-${Date.now()}`,
                sourceDeviceId: connection.source,
                targetDeviceId: connection.target,
                signalType: defaultSignalType,
                sourcePortIndex: srcPortIndex,
                targetPortIndex: dstPortIndex,
                level: edgeLevel,
              };
              setEdgeMetas((prev) => [...prev, newMeta]);
              setEdges((eds) =>
                addEdge(
                  buildFlowEdge(newMeta, availableHandlesByNode, {
                    isImpacted: false,
                    isTraced: false,
                    isDimmed: false,
                  }),
                  eds,
                ),
              );
              setSelectedEdgeId(newMeta.id);
              setSelectedNodeId(null);
              setInspectorOpen(true);
              setDirty(true);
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
              if (node.data.kind === 'Device') {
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
            onMoveStart={() => setContextMenu(null)}
            onEdgeClick={(_, edge) => {
              setSelectedEdgeId(edge.id);
              setSelectedNodeId(null);
              if (traceMode) {
                setTraceTarget({ kind: 'edge', edgeId: edge.id });
              }
            }}
            onPaneClick={() => {
              setSelectedNodeId(null);
              setSelectedEdgeId(null);
              setContextMenu(null);
            }}
            fitView
            forceColorMode="dark"
            deleteKeyCode={canEdit ? ['Backspace', 'Delete'] : []}
          >
            <Background variant={BackgroundVariant.Dots} gap={18} size={1} color="#2a3545" />
            <Controls />
            <MiniMap
              pannable
              zoomable
              nodeColor={(node) => {
                const d = node.data as FlowNodeData | undefined;
                if (d?.kind === 'Group') return '#30363d';
                if (d?.kind === 'VirtualSource' || d?.kind === 'VirtualDestination') {
                  return '#58a6ff';
                }
                if (d?.health === 'connected') return '#2ea043';
                if (d?.health === 'warning') return '#d29922';
                return '#f85149';
              }}
            />
          </ReactFlow>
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
            activeTrace={activeTrace}
            canEdit={canEdit}
            canOperate={canOperate}
            onUpdateEdge={handleUpdateEdge}
            onRemoveEdge={handleRemoveEdge}
            onUpdateVirtualNode={handleUpdateVirtualNode}
            onRemoveVirtualNode={handleRemoveVirtualNode}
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
                      prev.filter(
                        (e) => e.sourceDeviceId !== deviceId && e.targetDeviceId !== deviceId,
                      ),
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
          onOpenInternalSetup={(deviceId) => {
            onOpenVideohubSetup?.(deviceId);
          }}
          onOpenOperations={(deviceId) => {
            onInspectDevice(deviceId);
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
