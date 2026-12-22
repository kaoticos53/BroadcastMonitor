import type { PortMediaType, SignalType, TopologyEdge, TopologyNodePosition } from '../types/broadcast';

export interface SignalTypeStyle {
  label: string;
  stroke: string;
  strokeDasharray?: string;
  badgeClass: string;
}

export const SIGNAL_TYPES: SignalType[] = [
  'Sdi',
  'St2110',
  'Audio',
  'Tally',
  'Control',
  'Power',
  'Reference',
  'Generic',
];

export const SIGNAL_TYPE_STYLES: Record<SignalType, SignalTypeStyle> = {
  Sdi: {
    label: 'SDI',
    stroke: '#58a6ff',
    badgeClass: 'sig-badge-sdi',
  },
  St2110: {
    label: 'ST 2110',
    stroke: '#39d0d8',
    badgeClass: 'sig-badge-st2110',
  },
  Audio: {
    label: 'Audio',
    stroke: '#3fb950',
    badgeClass: 'sig-badge-audio',
  },
  Tally: {
    label: 'Tally',
    stroke: '#f78166',
    strokeDasharray: '6 4',
    badgeClass: 'sig-badge-tally',
  },
  Control: {
    label: 'Control',
    stroke: '#8b949e',
    strokeDasharray: '2 4',
    badgeClass: 'sig-badge-control',
  },
  Power: {
    label: 'Power',
    stroke: '#d29922',
    strokeDasharray: '8 3',
    badgeClass: 'sig-badge-power',
  },
  Reference: {
    label: 'Ref/Sync',
    stroke: '#a371f7',
    strokeDasharray: '4 4',
    badgeClass: 'sig-badge-ref',
  },
  Generic: {
    label: 'Generic',
    stroke: '#6e7681',
    badgeClass: 'sig-badge-generic',
  },
};

export function getSignalTypeStyle(signalType?: SignalType | null): SignalTypeStyle {
  return SIGNAL_TYPE_STYLES[signalType ?? 'Generic'] ?? SIGNAL_TYPE_STYLES.Generic;
}

export function inferSignalTypeFromPortMedia(
  sourceMedia?: PortMediaType | null,
  targetMedia?: PortMediaType | null,
): SignalType {
  if (
    sourceMedia === 'Sdi3G' ||
    sourceMedia === 'Sdi6G' ||
    sourceMedia === 'Sdi12G' ||
    sourceMedia === 'OpticalSdi'
  ) {
    return targetMedia === 'FiberSt2110' ? 'St2110' : 'Sdi';
  }
  if (sourceMedia === 'FiberSt2110') {
    return 'St2110';
  }
  if (sourceMedia === 'AesAudio' || sourceMedia === 'Madi' || sourceMedia === 'Dante') {
    return 'Audio';
  }
  if (sourceMedia === 'TslUmd') {
    return 'Tally';
  }
  if (
    sourceMedia === 'Rs232' ||
    sourceMedia === 'Rs422' ||
    sourceMedia === 'EthernetControl' ||
    sourceMedia === 'Gpi'
  ) {
    return 'Control';
  }
  if (sourceMedia === 'Genlock' || sourceMedia === 'Ptp') {
    return 'Reference';
  }
  if (sourceMedia === 'AcPower') {
    return 'Power';
  }
  return 'Generic';
}

/**
 * Left-to-right topological layering (cycle-safe) for broadcast signal flow.
 */
export function computeHierarchicalLayout(
  nodes: TopologyNodePosition[],
  edges: TopologyEdge[],
  nodeHeights?: Map<string, number>,
): Map<string, { x: number; y: number }> {
  const result = new Map<string, { x: number; y: number }>();
  const flowNodes = nodes.filter((n) => (n.kind ?? 'Device') !== 'Group');
  if (flowNodes.length === 0) {
    return result;
  }

  const nodeIdSet = new Set(flowNodes.map((n) => n.deviceId));
  const outgoing = new Map<string, string[]>();
  const inDegree = new Map<string, number>();

  for (const node of flowNodes) {
    outgoing.set(node.deviceId, []);
    inDegree.set(node.deviceId, 0);
  }

  for (const edge of edges) {
    if (!nodeIdSet.has(edge.sourceDeviceId) || !nodeIdSet.has(edge.targetDeviceId)) {
      continue;
    }
    if (edge.sourceDeviceId === edge.targetDeviceId) {
      continue;
    }
    outgoing.get(edge.sourceDeviceId)!.push(edge.targetDeviceId);
    inDegree.set(edge.targetDeviceId, (inDegree.get(edge.targetDeviceId) ?? 0) + 1);
  }

  const layerByNode = new Map<string, number>();
  const queue: string[] = [];

  for (const node of flowNodes) {
    if ((inDegree.get(node.deviceId) ?? 0) === 0 || node.kind === 'VirtualSource') {
      layerByNode.set(node.deviceId, 0);
      queue.push(node.deviceId);
    }
  }

  // BFS longest-path approximation with bounded relaxations to avoid cycle spinning.
  const relaxCount = new Map<string, number>();
  const maxRelax = Math.max(flowNodes.length, 4);

  while (queue.length > 0) {
    const current = queue.shift()!;
    const currentLayer = layerByNode.get(current) ?? 0;

    for (const target of outgoing.get(current) ?? []) {
      const nextLayer = currentLayer + 1;
      const existing = layerByNode.get(target) ?? -1;
      const count = relaxCount.get(target) ?? 0;
      if (nextLayer > existing && count < maxRelax) {
        layerByNode.set(target, nextLayer);
        relaxCount.set(target, count + 1);
        queue.push(target);
      }
    }
  }

  let maxLayer = 0;
  for (const layer of layerByNode.values()) {
    if (layer > maxLayer) maxLayer = layer;
  }

  for (const node of flowNodes) {
    if (!layerByNode.has(node.deviceId)) {
      layerByNode.set(node.deviceId, node.kind === 'VirtualDestination' ? maxLayer : 0);
    } else if (node.kind === 'VirtualDestination') {
      layerByNode.set(node.deviceId, Math.max(layerByNode.get(node.deviceId)!, maxLayer));
    }
  }

  const byLayer = new Map<number, TopologyNodePosition[]>();
  for (const node of flowNodes) {
    const layer = layerByNode.get(node.deviceId) ?? 0;
    const list = byLayer.get(layer) ?? [];
    list.push(node);
    byLayer.set(layer, list);
  }

  const xStep = 340;
  const baseX = 70;
  const baseY = 70;
  const defaultHeight = 160;
  const verticalGap = 36;

  const sortedLayers = Array.from(byLayer.keys()).sort((a, b) => a - b);
  let maxLayerTotalHeight = 0;
  const layerHeights = new Map<number, number>();

  for (const layer of sortedLayers) {
    const group = byLayer.get(layer)!;
    group.sort((a, b) => {
      const aKind = a.kind ?? 'Device';
      const bKind = b.kind ?? 'Device';
      if (aKind !== bKind) {
        return aKind.localeCompare(bKind);
      }
      return (a.label ?? a.deviceId).localeCompare(b.label ?? b.deviceId);
    });

    const total = group.reduce(
      (sum, node, idx) =>
        sum + (nodeHeights?.get(node.deviceId) ?? defaultHeight) + (idx > 0 ? verticalGap : 0),
      0,
    );
    layerHeights.set(layer, total);
    if (total > maxLayerTotalHeight) {
      maxLayerTotalHeight = total;
    }
  }

  for (const layer of sortedLayers) {
    const group = byLayer.get(layer)!;
    const total = layerHeights.get(layer) ?? 0;
    let currentY = baseY + Math.max(0, (maxLayerTotalHeight - total) / 2);

    for (const node of group) {
      result.set(node.deviceId, {
        x: Math.round(baseX + layer * xStep),
        y: Math.round(currentY),
      });
      currentY += (nodeHeights?.get(node.deviceId) ?? defaultHeight) + verticalGap;
    }
  }

  return result;
}
