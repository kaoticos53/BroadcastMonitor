import type { PortMediaType, SignalType, TopologyEdge, TopologyNodePosition } from '../types/broadcast';

export {
  SIGNAL_TYPES,
  SIGNAL_TYPE_STYLES,
  getSignalTypeStyle,
  type SignalFamily,
  type SignalTypeStyle,
} from './signalPalette';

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
  if (sourceMedia === 'AesAudio') {
    return 'AudioAes';
  }
  if (sourceMedia === 'Dante') {
    return 'AudioDante';
  }
  if (sourceMedia === 'Madi') {
    return 'Audio';
  }
  if (sourceMedia === 'TslUmd') {
    return 'Tally';
  }
  if (sourceMedia === 'EthernetControl') {
    return 'Ethernet';
  }
  if (sourceMedia === 'Rs232' || sourceMedia === 'Rs422' || sourceMedia === 'Gpi') {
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
 * Places Off-Page Input connectors at layer 0 and Output connectors at max layer.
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
    const isInputOffPage =
      node.kind === 'OffPageConnector' && (node.offPageDirection ?? 'Input') === 'Input';
    if ((inDegree.get(node.deviceId) ?? 0) === 0 || node.kind === 'VirtualSource' || isInputOffPage) {
      layerByNode.set(node.deviceId, 0);
      queue.push(node.deviceId);
    }
  }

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
    const isOutputOffPage =
      node.kind === 'OffPageConnector' && node.offPageDirection === 'Output';
    if (!layerByNode.has(node.deviceId)) {
      layerByNode.set(
        node.deviceId,
        node.kind === 'VirtualDestination' || isOutputOffPage ? maxLayer : 0,
      );
    } else if (node.kind === 'VirtualDestination' || isOutputOffPage) {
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

  const xStep = 440;
  const baseX = 70;
  const baseY = 90;
  const defaultHeight = 160;
  const verticalGap = 48;

  const sortedLayers = Array.from(byLayer.keys()).sort((a, b) => a - b);
  let maxLayerTotalHeight = 0;
  const layerHeights = new Map<number, number>();

  for (const layer of sortedLayers) {
    const group = byLayer.get(layer)!;
    group.sort((a, b) => {
      const aGroup = a.groupId ?? '';
      const bGroup = b.groupId ?? '';
      if (aGroup !== bGroup) return aGroup.localeCompare(bGroup);
      const aKind = a.kind ?? 'Device';
      const bKind = b.kind ?? 'Device';
      if (aKind !== bKind) return aKind.localeCompare(bKind);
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

/**
 * Computes tight bounding boxes for Room/Group nodes that own child nodes via groupId.
 */
export function computeRoomContainerBounds(
  nodes: TopologyNodePosition[],
  positions: Map<string, { x: number; y: number }>,
  nodeSizes: Map<string, { width: number; height: number }>,
): Map<string, { x: number; y: number; width: number; height: number }> {
  const bounds = new Map<string, { x: number; y: number; width: number; height: number }>();
  const padX = 28;
  const padTop = 44;
  const padBottom = 24;

  const groupNodes = nodes.filter((n) => n.kind === 'Group');
  for (const grp of groupNodes) {
    const members = nodes.filter((n) => n.kind !== 'Group' && n.groupId === grp.deviceId);
    if (members.length === 0) continue;

    let minX = Infinity;
    let minY = Infinity;
    let maxX = -Infinity;
    let maxY = -Infinity;

    for (const member of members) {
      const pos = positions.get(member.deviceId) ?? { x: member.x, y: member.y };
      const size = nodeSizes.get(member.deviceId) ?? { width: 320, height: 180 };
      minX = Math.min(minX, pos.x);
      minY = Math.min(minY, pos.y);
      maxX = Math.max(maxX, pos.x + size.width);
      maxY = Math.max(maxY, pos.y + size.height);
    }

    bounds.set(grp.deviceId, {
      x: Math.round(minX - padX),
      y: Math.round(minY - padTop),
      width: Math.round(maxX - minX + padX * 2),
      height: Math.round(maxY - minY + padTop + padBottom),
    });
  }

  return bounds;
}
