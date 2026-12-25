import { Handle, Position, type NodeProps } from '@xyflow/react';
import type {
  Alarm,
  Crosspoint,
  DeviceBlueprint,
  DeviceSummary,
  Parameter,
  PortMediaType,
  ResolvedPortLabel,
  RouterConfigurationSnapshot,
  RouterLockOwnership,
  RouterPort,
  TopologyNodeKind,
  UmdUpdate,
} from '../../types/broadcast';
import { formatPortMediaLabel } from '../../utils/portMedia';
import { BroadcastWireEdge } from './BroadcastWireEdge';
import { EquipmentBlockNode } from './EquipmentBlockNode';
import { OffPageConnectorNode } from './OffPageConnectorNode';
import { RoomContainerNode } from './RoomContainerNode';
import { SubsystemBlockNode } from './SubsystemBlockNode';
import {
  DEV_IN_HANDLE,
  DEV_OUT_HANDLE,
  LARGE_NODE_PORT_THRESHOLD,
  PORT_GROUP_META,
  groupFromLevel,
  inputPortHandleId,
  levelFromGroup,
  outputPortHandleId,
  portGroupFromMedia,
  type AnyFlowNode,
  type InputPortDisplay,
  type NodeHealth,
  type OutputPortDisplay,
  type PortGroup,
} from './types';

export function VirtualFlowNodeComponent({ data, selected }: NodeProps<AnyFlowNode>) {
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

export const NODE_TYPES = {
  device: EquipmentBlockNode,
  virtual: VirtualFlowNodeComponent,
  group: RoomContainerNode,
  subsystem: SubsystemBlockNode,
  offpage: OffPageConnectorNode,
};

export const EDGE_TYPES = {
  broadcastWire: BroadcastWireEdge,
};

export function resolveNodeType(
  kind?: TopologyNodeKind,
): 'device' | 'virtual' | 'group' | 'subsystem' | 'offpage' {
  if (kind === 'VirtualSource' || kind === 'VirtualDestination') return 'virtual';
  if (kind === 'Group') return 'group';
  if (kind === 'Subsystem') return 'subsystem';
  if (kind === 'OffPageConnector') return 'offpage';
  return 'device';
}

export function computeHealth(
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

export function defaultGridPosition(index: number): { x: number; y: number } {
  const columns = 3;
  const col = index % columns;
  const row = Math.floor(index / columns);
  return { x: 80 + col * 460, y: 90 + row * 340 };
}

export function estimateNodeSize(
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

export function extractTopKpis(params: Parameter[]): { label: string; value: string }[] {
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

