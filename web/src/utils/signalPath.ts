import type {
  Alarm,
  Crosspoint,
  DeviceSummary,
  ResolvedPortLabel,
  RouterPort,
  SignalEssence,
  SignalType,
  TopologyEdge,
  TopologyNodePosition,
} from '../types/broadcast';

export interface SignalTraceHopView {
  nodeId: string;
  direction: 'upstream' | 'origin' | 'downstream';
  edgeId?: string;
  signalType?: SignalType;
  portLabel?: string;
}

export interface SignalTraceViewResult {
  nodeIds: Set<string>;
  edgeIds: Set<string>;
  hops: SignalTraceHopView[];
}

export interface FaultImpactViewResult {
  rootCauseNodeIds: Set<string>;
  impactedNodeIds: Set<string>;
  impactedEdgeIds: Set<string>;
}

export type TraceTarget =
  | { kind: 'node'; nodeId: string; portIndex?: number | null; isOutputPort?: boolean; level?: string }
  | { kind: 'edge'; edgeId: string };

function isSignalEdge(edge: TopologyEdge): boolean {
  const sig = edge.signalType ?? 'Generic';
  return sig !== 'Control' && sig !== 'Power' && sig !== 'Reference' && sig !== 'Ethernet';
}

function isFaultPropagatingEdge(edge: TopologyEdge): boolean {
  const sig = edge.signalType ?? 'Generic';
  return sig !== 'Control' && sig !== 'Ethernet';
}

function normalizeLevel(level?: string | null): string {
  return level && level.trim().length > 0 ? level.trim() : 'Video';
}

function matchesLevel(cpLevel: string, targetLevel: string): boolean {
  return normalizeLevel(cpLevel).toLowerCase() === targetLevel.toLowerCase();
}

function edgeMatchesLevel(edge: TopologyEdge, level: string): boolean {
  if (!edge.level || edge.level.trim().length === 0) {
    if (edge.signalType === 'Audio') {
      return level.toLowerCase() === 'audio';
    }
    return true;
  }
  return edge.level.trim().toLowerCase() === level.toLowerCase();
}

function formatPortLabel(
  portsByDevice: Record<string, RouterPort[]>,
  deviceId: string,
  direction: 'Input' | 'Output',
  portIndex?: number | null,
): string | undefined {
  if (portIndex === null || portIndex === undefined) {
    return undefined;
  }
  const ports = portsByDevice[deviceId] ?? [];
  const found = ports.find((p) => p.direction === direction && p.index === portIndex);
  const prefix = direction === 'Input' ? 'In' : 'Out';
  return found ? `${prefix} ${portIndex}: ${found.label}` : `${prefix} ${portIndex}`;
}

export function traceSignalPath(
  edges: TopologyEdge[],
  crosspointsByDevice: Record<string, Crosspoint[]>,
  portsByDevice: Record<string, RouterPort[]>,
  target: TraceTarget,
): SignalTraceViewResult {
  const incoming = new Map<string, TopologyEdge[]>();
  const outgoing = new Map<string, TopologyEdge[]>();
  for (const edge of edges) {
    const inList = incoming.get(edge.targetDeviceId) ?? [];
    inList.push(edge);
    incoming.set(edge.targetDeviceId, inList);

    const outList = outgoing.get(edge.sourceDeviceId) ?? [];
    outList.push(edge);
    outgoing.set(edge.sourceDeviceId, outList);
  }

  const nodeIds = new Set<string>();
  const edgeIds = new Set<string>();
  const upstreamHops: SignalTraceHopView[] = [];
  const downstreamHops: SignalTraceHopView[] = [];
  const visited = new Set<string>();

  const traverseUpstream = (
    nodeId: string,
    portIndex: number | null | undefined,
    isOutputPort: boolean,
    level: string,
  ) => {
    const key = `u:${nodeId}:${portIndex ?? '*'}:${isOutputPort ? 'o' : 'i'}:${level.toLowerCase()}`;
    if (visited.has(key)) return;
    visited.add(key);

    const inEdges = incoming.get(nodeId) ?? [];
    if (inEdges.length === 0) return;

    const crosspoints = crosspointsByDevice[nodeId] ?? [];
    const hasLevelXpt = crosspoints.some((cp) => matchesLevel(cp.level, level));

    let allowedInputs: Set<number> | null = null;
    if (isOutputPort && hasLevelXpt) {
      allowedInputs = new Set(
        crosspoints
          .filter(
            (cp) =>
              matchesLevel(cp.level, level) &&
              (portIndex === null || portIndex === undefined || cp.destinationIndex === portIndex),
          )
          .map((cp) => cp.sourceIndex),
      );
    } else if (!isOutputPort && portIndex !== null && portIndex !== undefined) {
      allowedInputs = new Set([portIndex]);
    }

    for (const edge of inEdges) {
      if (!isSignalEdge(edge) || !edgeMatchesLevel(edge, level)) continue;
      if (
        allowedInputs &&
        edge.targetPortIndex !== null &&
        edge.targetPortIndex !== undefined &&
        !allowedInputs.has(edge.targetPortIndex)
      ) {
        continue;
      }
      if (
        isOutputPort &&
        hasLevelXpt &&
        portIndex !== null &&
        portIndex !== undefined &&
        allowedInputs?.size === 0
      ) {
        continue;
      }

      edgeIds.add(edge.id);
      nodeIds.add(edge.sourceDeviceId);
      upstreamHops.push({
        nodeId: edge.sourceDeviceId,
        direction: 'upstream',
        edgeId: edge.id,
        signalType: edge.signalType ?? 'Generic',
        portLabel: formatPortLabel(portsByDevice, edge.sourceDeviceId, 'Output', edge.sourcePortIndex),
      });

      traverseUpstream(edge.sourceDeviceId, edge.sourcePortIndex, true, level);
    }
  };

  const traverseDownstream = (
    nodeId: string,
    portIndex: number | null | undefined,
    isOutputPort: boolean,
    level: string,
  ) => {
    const key = `d:${nodeId}:${portIndex ?? '*'}:${isOutputPort ? 'o' : 'i'}:${level.toLowerCase()}`;
    if (visited.has(key)) return;
    visited.add(key);

    const outEdges = outgoing.get(nodeId) ?? [];
    if (outEdges.length === 0) return;

    const crosspoints = crosspointsByDevice[nodeId] ?? [];
    const hasLevelXpt = crosspoints.some((cp) => matchesLevel(cp.level, level));

    let allowedOutputs: Set<number> | null = null;
    if (!isOutputPort && hasLevelXpt) {
      allowedOutputs = new Set(
        crosspoints
          .filter(
            (cp) =>
              matchesLevel(cp.level, level) &&
              (portIndex === null || portIndex === undefined || cp.sourceIndex === portIndex),
          )
          .map((cp) => cp.destinationIndex),
      );
    } else if (isOutputPort && portIndex !== null && portIndex !== undefined) {
      allowedOutputs = new Set([portIndex]);
    }

    for (const edge of outEdges) {
      if (!isSignalEdge(edge) || !edgeMatchesLevel(edge, level)) continue;
      if (
        allowedOutputs &&
        edge.sourcePortIndex !== null &&
        edge.sourcePortIndex !== undefined &&
        !allowedOutputs.has(edge.sourcePortIndex)
      ) {
        continue;
      }
      if (
        !isOutputPort &&
        hasLevelXpt &&
        portIndex !== null &&
        portIndex !== undefined &&
        allowedOutputs?.size === 0
      ) {
        continue;
      }

      edgeIds.add(edge.id);
      nodeIds.add(edge.targetDeviceId);
      downstreamHops.push({
        nodeId: edge.targetDeviceId,
        direction: 'downstream',
        edgeId: edge.id,
        signalType: edge.signalType ?? 'Generic',
        portLabel: formatPortLabel(portsByDevice, edge.targetDeviceId, 'Input', edge.targetPortIndex),
      });

      traverseDownstream(edge.targetDeviceId, edge.targetPortIndex, false, level);
    }
  };

  if (target.kind === 'edge') {
    const edge = edges.find((e) => e.id === target.edgeId);
    if (!edge) {
      return { nodeIds, edgeIds, hops: [] };
    }
    const level = normalizeLevel(edge.level);
    nodeIds.add(edge.sourceDeviceId);
    nodeIds.add(edge.targetDeviceId);
    edgeIds.add(edge.id);

    traverseUpstream(edge.sourceDeviceId, edge.sourcePortIndex, true, level);
    upstreamHops.reverse();

    const originHop: SignalTraceHopView = {
      nodeId: edge.sourceDeviceId,
      direction: 'origin',
      edgeId: edge.id,
      signalType: edge.signalType ?? 'Generic',
      portLabel: formatPortLabel(portsByDevice, edge.sourceDeviceId, 'Output', edge.sourcePortIndex),
    };

    downstreamHops.push({
      nodeId: edge.targetDeviceId,
      direction: 'downstream',
      edgeId: edge.id,
      signalType: edge.signalType ?? 'Generic',
      portLabel: formatPortLabel(portsByDevice, edge.targetDeviceId, 'Input', edge.targetPortIndex),
    });

    traverseDownstream(edge.targetDeviceId, edge.targetPortIndex, false, level);
    return { nodeIds, edgeIds, hops: [...upstreamHops, originHop, ...downstreamHops] };
  }

  const level = normalizeLevel(target.level);
  nodeIds.add(target.nodeId);
  traverseUpstream(target.nodeId, target.portIndex, target.isOutputPort ?? true, level);
  upstreamHops.reverse();

  const originHop: SignalTraceHopView = {
    nodeId: target.nodeId,
    direction: 'origin',
    portLabel:
      target.portIndex !== null && target.portIndex !== undefined
        ? formatPortLabel(
            portsByDevice,
            target.nodeId,
            target.isOutputPort === false ? 'Input' : 'Output',
            target.portIndex,
          )
        : undefined,
  };

  traverseDownstream(target.nodeId, target.portIndex, target.isOutputPort ?? true, level);
  return { nodeIds, edgeIds, hops: [...upstreamHops, originHop, ...downstreamHops] };
}

export function computeFaultImpact(
  nodes: TopologyNodePosition[],
  edges: TopologyEdge[],
  devices: DeviceSummary[],
  alarms: Alarm[],
  crosspointsByDevice: Record<string, Crosspoint[]>,
): FaultImpactViewResult {
  const deviceById = new Map(devices.map((d) => [d.id, d]));
  const criticalAlarmDevices = new Set<string>();
  for (const alarm of alarms) {
    if (alarm.state === 'Active' && alarm.severity === 'Critical') {
      criticalAlarmDevices.add(alarm.deviceId);
    }
  }

  const outgoing = new Map<string, TopologyEdge[]>();
  for (const edge of edges) {
    const list = outgoing.get(edge.sourceDeviceId) ?? [];
    list.push(edge);
    outgoing.set(edge.sourceDeviceId, list);
  }

  const rootCauseNodeIds = new Set<string>();
  const impactedNodeIds = new Set<string>();
  const impactedEdgeIds = new Set<string>();

  for (const node of nodes) {
    if ((node.kind ?? 'Device') === 'Group') continue;
    const device = deviceById.get(node.deviceId);
    const isDown =
      device?.connectionState === 'Disconnected' ||
      device?.connectionState === 'Faulted' ||
      criticalAlarmDevices.has(node.deviceId);
    if (isDown) {
      rootCauseNodeIds.add(node.deviceId);
    }
  }

  interface QueueItem {
    nodeId: string;
    inputPort: number | null;
    level: string | null;
    deviceWide: boolean;
  }

  const queue: QueueItem[] = [];
  const visited = new Set<string>();

  for (const rootId of rootCauseNodeIds) {
    const key = `${rootId}:*:wide`;
    if (!visited.has(key)) {
      visited.add(key);
      queue.push({ nodeId: rootId, inputPort: null, level: null, deviceWide: true });
    }
  }

  while (queue.length > 0) {
    const item = queue.shift()!;
    const outEdges = outgoing.get(item.nodeId) ?? [];
    const crosspoints = crosspointsByDevice[item.nodeId] ?? [];
    const normLevel = item.level ? normalizeLevel(item.level) : null;

    for (const edge of outEdges) {
      if (!isFaultPropagatingEdge(edge)) continue;

      let shouldPropagate = item.deviceWide || !isSignalEdge(edge);
      if (!shouldPropagate) {
        if (
          item.inputPort !== null &&
          normLevel &&
          crosspoints.some((cp) => matchesLevel(cp.level, normLevel))
        ) {
          const routedOutputs = new Set(
            crosspoints
              .filter((cp) => matchesLevel(cp.level, normLevel) && cp.sourceIndex === item.inputPort)
              .map((cp) => cp.destinationIndex),
          );
          shouldPropagate =
            edge.sourcePortIndex === null ||
            edge.sourcePortIndex === undefined ||
            routedOutputs.has(edge.sourcePortIndex);
        } else {
          shouldPropagate = true;
        }
      }

      if (!shouldPropagate) continue;

      impactedEdgeIds.add(edge.id);
      if (!rootCauseNodeIds.has(edge.targetDeviceId)) {
        impactedNodeIds.add(edge.targetDeviceId);
      }

      const nextWide =
        edge.signalType === 'Power' ||
        edge.signalType === 'Reference' ||
        edge.targetPortIndex === null ||
        edge.targetPortIndex === undefined;
      const nextLevel = edge.level ?? normLevel;
      const key = `${edge.targetDeviceId}:${nextWide ? '*' : edge.targetPortIndex}:${nextLevel ?? ''}:${nextWide ? 'w' : 'p'}`;

      if (!visited.has(key)) {
        visited.add(key);
        queue.push({
          nodeId: edge.targetDeviceId,
          inputPort: nextWide ? null : edge.targetPortIndex ?? null,
          level: nextLevel,
          deviceWide: nextWide,
        });
      }
    }
  }

  return { rootCauseNodeIds, impactedNodeIds, impactedEdgeIds };
}

export interface LivePortSignal {
  signalName: string | null;
  isLos: boolean;
  isOrigin: boolean;
}

export interface LivePortSignalContext {
  edges: TopologyEdge[];
  crosspointsByDevice: Record<string, Crosspoint[]>;
  devicesById: Map<string, DeviceSummary>;
  virtualNodesById: Map<string, TopologyNodePosition>;
  signalEssencesByDevice?: Record<string, SignalEssence[]>;
  resolvedPortLabelsByDevice?: Record<string, ResolvedPortLabel[]>;
  edgeSignals?: Record<string, SignalEssence | null>;
  impactedNodeIds?: Set<string>;
  rootCauseNodeIds?: Set<string>;
  impactedEdgeIds?: Set<string>;
}

export function resolveLivePortSignal(
  ctx: LivePortSignalContext,
  deviceId: string,
  direction: 'Input' | 'Output',
  level: string,
  portIndex: number,
): LivePortSignal {
  const incoming = new Map<string, TopologyEdge[]>();
  for (const edge of ctx.edges) {
    if (!isSignalEdge(edge)) continue;
    const list = incoming.get(edge.targetDeviceId) ?? [];
    list.push(edge);
    incoming.set(edge.targetDeviceId, list);
  }

  const findResolved = (devId: string, dir: 'Input' | 'Output', lvl: string, idx: number) =>
    (ctx.resolvedPortLabelsByDevice?.[devId] ?? []).find(
      (r) =>
        r.direction === dir &&
        r.portIndex === idx &&
        normalizeLevel(r.level).toLowerCase() === normalizeLevel(lvl).toLowerCase(),
    );

  const findEssence = (devId: string, idx: number) =>
    (ctx.signalEssencesByDevice?.[devId] ?? []).find((e) => e.sourcePortIndex === idx);

  const visited = new Set<string>();

  const trace = (
    nodeId: string,
    dir: 'Input' | 'Output',
    lvl: string,
    idx: number,
  ): LivePortSignal => {
    const key = `${nodeId}|${dir}|${normalizeLevel(lvl).toLowerCase()}|${idx}`;
    if (visited.has(key)) {
      return { signalName: null, isLos: false, isOrigin: false };
    }
    visited.add(key);

    const nodeImpacted =
      Boolean(ctx.rootCauseNodeIds?.has(nodeId)) || Boolean(ctx.impactedNodeIds?.has(nodeId));
    const device = ctx.devicesById.get(nodeId);
    const virtualNode = ctx.virtualNodesById.get(nodeId);

    // Originating signal source output.
    if (dir === 'Output') {
      const essence = findEssence(nodeId, idx);
      const isSourceDevice =
        Boolean(device?.capabilities.includes('SignalSourceProvider')) ||
        Boolean(essence) ||
        virtualNode?.kind === 'VirtualSource';

      if (isSourceDevice) {
        const resolved = findResolved(nodeId, 'Output', lvl, idx);
        const lost =
          nodeImpacted ||
          (essence
            ? essence.presence === 'LossOfSignal' || !essence.syncLocked
            : Boolean(resolved?.isLostOrImpacted));
        const originLabel =
          resolved?.fixedLabel ||
          essence?.signalName ||
          resolved?.nativeLabel ||
          virtualNode?.label ||
          device?.name ||
          `${nodeId} OUT ${idx + 1}`;
        return { signalName: lost ? null : originLabel, isLos: lost, isOrigin: true };
      }
    }

    // Router output follows active crosspoint to its routed input.
    if (dir === 'Output') {
      const xpts = ctx.crosspointsByDevice[nodeId] ?? [];
      const hasLevelXpt = xpts.some((cp) => matchesLevel(cp.level, lvl));
      if (hasLevelXpt) {
        const routed = xpts.find(
          (cp) => matchesLevel(cp.level, lvl) && cp.destinationIndex === idx,
        );
        if (!routed) {
          return { signalName: null, isLos: nodeImpacted, isOrigin: false };
        }
        const inputLevel = lvl.toLowerCase() === 'monitoring' ? 'Video' : lvl;
        const upstream = trace(nodeId, 'Input', inputLevel, routed.sourceIndex);
        return {
          signalName: nodeImpacted ? null : upstream.signalName,
          isLos: nodeImpacted || upstream.isLos,
          isOrigin: false,
        };
      }
    }

    // Follow incoming signal edge connected to this Input (or pass-through Output).
    const inEdges = (incoming.get(nodeId) ?? [])
      .filter((e) => edgeMatchesLevel(e, lvl))
      .filter(
        (e) =>
          dir !== 'Input' ||
          e.targetPortIndex === null ||
          e.targetPortIndex === undefined ||
          e.targetPortIndex === idx,
      )
      .sort((a, b) => {
        const aExact = a.targetPortIndex === idx ? 0 : 1;
        const bExact = b.targetPortIndex === idx ? 0 : 1;
        return aExact !== bExact ? aExact - bExact : a.id.localeCompare(b.id);
      });

    for (const edge of inEdges) {
      const edgeImpacted = Boolean(ctx.impactedEdgeIds?.has(edge.id));
      const upstream = trace(
        edge.sourceDeviceId,
        'Output',
        lvl,
        edge.sourcePortIndex ?? 0,
      );
      if (upstream.signalName || upstream.isLos) {
        const lost = nodeImpacted || edgeImpacted || upstream.isLos;
        return {
          signalName: lost ? null : upstream.signalName,
          isLos: lost,
          isOrigin: false,
        };
      }

      const edgeEssence = ctx.edgeSignals?.[edge.id];
      if (edgeEssence) {
        const lost =
          nodeImpacted ||
          edgeImpacted ||
          edgeEssence.presence === 'LossOfSignal' ||
          !edgeEssence.syncLocked;
        return {
          signalName: lost ? null : edgeEssence.signalName,
          isLos: lost,
          isOrigin: false,
        };
      }
    }

    const resolved = findResolved(nodeId, dir, lvl, idx);
    if (resolved?.tracedSourceLabel || resolved?.isLostOrImpacted) {
      const lost = nodeImpacted || Boolean(resolved.isLostOrImpacted);
      return {
        signalName: lost ? null : (resolved.tracedSourceLabel ?? null),
        isLos: lost,
        isOrigin: false,
      };
    }

    return { signalName: null, isLos: nodeImpacted, isOrigin: false };
  };

  return trace(deviceId, direction, normalizeLevel(level), portIndex);
}
