import type {
  BoundaryPortRef,
  TopologyEdge,
  TopologyLayout,
  TopologyNodePosition,
} from '../types/broadcast';
import { formatMacroSignalSummary } from './topologyHierarchy';

export interface SpatialRect {
  id: string;
  x: number;
  y: number;
  width: number;
  height: number;
}

export interface EncapsulationOptions {
  label: string;
  childTopologyId: string;
  subsystemNodeId?: string;
}

export interface EncapsulationResult {
  parentLayout: TopologyLayout;
  childLayout: TopologyLayout;
  subsystemNodeId: string;
  createdPins: number;
}

export function findContainingRoom(
  center: { x: number; y: number },
  rooms: SpatialRect[],
): string | null {
  // Prefer the smallest containing room if nested.
  let best: SpatialRect | null = null;
  let bestArea = Infinity;

  for (const room of rooms) {
    const inside =
      center.x >= room.x &&
      center.x <= room.x + room.width &&
      center.y >= room.y &&
      center.y <= room.y + room.height;
    if (!inside) continue;
    const area = room.width * room.height;
    if (area < bestArea) {
      best = room;
      bestArea = area;
    }
  }

  return best?.id ?? null;
}

export function findDropSubsystem(
  center: { x: number; y: number },
  subsystems: SpatialRect[],
  draggedNodeId: string,
): string | null {
  for (const sub of subsystems) {
    if (sub.id === draggedNodeId) continue;
    if (
      center.x >= sub.x &&
      center.x <= sub.x + sub.width &&
      center.y >= sub.y &&
      center.y <= sub.y + sub.height
    ) {
      return sub.id;
    }
  }
  return null;
}

export function encapsulateSelectionIntoSubsystem(
  parentLayout: TopologyLayout,
  selectedNodeIds: string[],
  options: EncapsulationOptions,
): EncapsulationResult {
  const nodeById = new Map(parentLayout.nodes.map((n) => [n.deviceId, n]));
  const selectedNodes = selectedNodeIds
    .map((id) => nodeById.get(id))
    .filter((n): n is TopologyNodePosition => Boolean(n && n.kind !== 'Group'));

  const selectedSet = new Set(selectedNodes.map((n) => n.deviceId));
  const subsystemNodeId = options.subsystemNodeId || `sub-${options.childTopologyId}`;
  const now = new Date().toISOString();

  if (selectedNodes.length === 0) {
    return {
      parentLayout,
      childLayout: {
        id: options.childTopologyId,
        name: options.label,
        parentTopologyId: parentLayout.id ?? 'default',
        viewLevel: 'Detail',
        nodes: [],
        edges: [],
        updatedAt: now,
      },
      subsystemNodeId,
      createdPins: 0,
    };
  }

  // Centroid for the new subsystem block in parent.
  const minX = Math.min(...selectedNodes.map((n) => n.x));
  const minY = Math.min(...selectedNodes.map((n) => n.y));
  const avgX = selectedNodes.reduce((sum, n) => sum + n.x, 0) / selectedNodes.length;
  const avgY = selectedNodes.reduce((sum, n) => sum + n.y, 0) / selectedNodes.length;

  // Translate moved nodes cleanly inside child starting at (280, 100).
  const shiftX = 280 - minX;
  const shiftY = 100 - minY;
  const movedChildNodes: TopologyNodePosition[] = selectedNodes.map((n) => ({
    ...n,
    x: Math.round(n.x + shiftX),
    y: Math.round(n.y + shiftY),
    groupId: null,
  }));

  const maxChildX = Math.max(...movedChildNodes.map((n) => n.x + 320));
  const childConnectors: TopologyNodePosition[] = [];
  const boundaryPorts: BoundaryPortRef[] = [];
  const childEdges: TopologyEdge[] = [];
  const nextParentEdges: TopologyEdge[] = [];

  let inY = 100;
  let outY = 100;
  let pinCounter = 0;

  for (const edge of parentLayout.edges) {
    const srcIn = selectedSet.has(edge.sourceDeviceId);
    const dstIn = selectedSet.has(edge.targetDeviceId);

    if (srcIn && dstIn) {
      childEdges.push(edge);
      continue;
    }

    if (!srcIn && !dstIn) {
      nextParentEdges.push(edge);
      continue;
    }

    pinCounter += 1;
    const isIncoming = !srcIn && dstIn;
    const bpId = `bp-${isIncoming ? 'in' : 'out'}-${pinCounter}-${edge.id.slice(-6)}`;
    const opId = `op-${bpId}`;
    const portLabel =
      edge.wireLabel ||
      edge.label ||
      (isIncoming
        ? `IN ${pinCounter}`
        : `OUT ${pinCounter}`);

    const signalType = edge.signalType ?? 'Generic';
    const otherNode = nodeById.get(isIncoming ? edge.sourceDeviceId : edge.targetDeviceId);
    const targetRefLabel = otherNode?.label || otherNode?.deviceId || 'EXTERNAL';

    boundaryPorts.push({
      id: bpId,
      label: portLabel,
      direction: isIncoming ? 'Input' : 'Output',
      signalType,
      wireLabel: edge.wireLabel ?? null,
      offPageNodeId: opId,
      targetLabel: isIncoming ? `DE ${targetRefLabel}` : `A ${targetRefLabel}`,
    });

    childConnectors.push({
      deviceId: opId,
      x: isIncoming ? 40 : Math.round(maxChildX + 120),
      y: isIncoming ? inY : outY,
      kind: 'OffPageConnector',
      label: portLabel,
      offPageDirection: isIncoming ? 'Input' : 'Output',
      offPageTargetLabel: isIncoming ? `DE ${targetRefLabel}` : `A ${targetRefLabel}`,
      linkedBoundaryPortId: bpId,
      linkedTopologyId: parentLayout.id ?? 'default',
      signalType,
    });

    if (isIncoming) {
      inY += 84;
      nextParentEdges.push({
        ...edge,
        targetDeviceId: subsystemNodeId,
        targetPortIndex: null,
        targetBoundaryPortId: bpId,
      });
      childEdges.push({
        id: `${edge.id}-in`,
        sourceDeviceId: opId,
        targetDeviceId: edge.targetDeviceId,
        sourcePortIndex: null,
        targetPortIndex: edge.targetPortIndex ?? null,
        signalType,
        level: edge.level ?? null,
        label: edge.label ?? null,
        wireLabel: edge.wireLabel ?? null,
      });
    } else {
      outY += 84;
      nextParentEdges.push({
        ...edge,
        sourceDeviceId: subsystemNodeId,
        sourcePortIndex: null,
        sourceBoundaryPortId: bpId,
      });
      childEdges.push({
        id: `${edge.id}-out`,
        sourceDeviceId: edge.sourceDeviceId,
        targetDeviceId: opId,
        sourcePortIndex: edge.sourcePortIndex ?? null,
        targetPortIndex: null,
        signalType,
        level: edge.level ?? null,
        label: edge.label ?? null,
        wireLabel: edge.wireLabel ?? null,
      });
    }
  }

  const subsystemNode: TopologyNodePosition = {
    deviceId: subsystemNodeId,
    x: Math.round(avgX),
    y: Math.round(avgY),
    kind: 'Subsystem',
    label: options.label,
    childTopologyId: options.childTopologyId,
    boundaryPorts,
  };

  const nextParentNodes = [
    ...parentLayout.nodes.filter((n) => !selectedSet.has(n.deviceId)),
    subsystemNode,
  ];

  return {
    parentLayout: {
      ...parentLayout,
      nodes: nextParentNodes,
      edges: nextParentEdges,
      updatedAt: now,
    },
    childLayout: {
      id: options.childTopologyId,
      name: options.label,
      parentTopologyId: parentLayout.id ?? 'default',
      viewLevel: 'Detail',
      nodes: [...movedChildNodes, ...childConnectors],
      edges: childEdges,
      updatedAt: now,
    },
    subsystemNodeId,
    createdPins: pinCounter,
  };
}

export function moveNodeIntoSubsystem(
  parentLayout: TopologyLayout,
  childLayout: TopologyLayout,
  nodeId: string,
  subsystemNodeId: string,
): EncapsulationResult {
  const dragged = parentLayout.nodes.find((n) => n.deviceId === nodeId);
  const subsystem = parentLayout.nodes.find((n) => n.deviceId === subsystemNodeId);
  const now = new Date().toISOString();

  if (!dragged || !subsystem || dragged.kind === 'Group' || dragged.deviceId === subsystemNodeId) {
    return {
      parentLayout,
      childLayout,
      subsystemNodeId,
      createdPins: 0,
    };
  }

  // Pick non-overlapping slot inside child diagram.
  const childDevices = childLayout.nodes.filter(
    (n) => n.kind !== 'OffPageConnector' && n.kind !== 'Group',
  );
  const slotX =
    childDevices.length > 0 ? Math.max(...childDevices.map((n) => n.x)) + 40 : 300;
  const slotY =
    childDevices.length > 0 ? Math.max(...childDevices.map((n) => n.y)) + 200 : 120;

  const movedNode: TopologyNodePosition = {
    ...dragged,
    x: Math.round(slotX),
    y: Math.round(slotY),
    groupId: null,
  };

  const nextChildNodes: TopologyNodePosition[] = [...childLayout.nodes, movedNode];
  const nextChildEdges: TopologyEdge[] = [...childLayout.edges];
  const nextParentEdges: TopologyEdge[] = [];
  const nextBoundaryPorts: BoundaryPortRef[] = [...(subsystem.boundaryPorts ?? [])];

  let inY =
    childLayout.nodes
      .filter((n) => n.kind === 'OffPageConnector' && (n.offPageDirection ?? 'Input') === 'Input')
      .reduce((max, n) => Math.max(max, n.y + 84), 80);
  let outY =
    childLayout.nodes
      .filter((n) => n.kind === 'OffPageConnector' && n.offPageDirection === 'Output')
      .reduce((max, n) => Math.max(max, n.y + 84), 80);
  const rightX =
    Math.max(slotX + 360, ...nextChildNodes.map((n) => n.x + 220));

  let createdPins = 0;

  for (const edge of parentLayout.edges) {
    const isSrc = edge.sourceDeviceId === nodeId;
    const isDst = edge.targetDeviceId === nodeId;

    if (!isSrc && !isDst) {
      nextParentEdges.push(edge);
      continue;
    }

    // Edge already connects dragged node directly to this subsystem via a boundary pin.
    if (isSrc && edge.targetDeviceId === subsystemNodeId && edge.targetBoundaryPortId) {
      const targetOp = childLayout.nodes.find(
        (n) => n.kind === 'OffPageConnector' && n.linkedBoundaryPortId === edge.targetBoundaryPortId,
      );
      if (targetOp) {
        nextChildEdges.push({
          ...edge,
          id: `${edge.id}-moved`,
          targetDeviceId: targetOp.deviceId,
          targetPortIndex: null,
          targetBoundaryPortId: null,
        });
        continue;
      }
    }
    if (isDst && edge.sourceDeviceId === subsystemNodeId && edge.sourceBoundaryPortId) {
      const srcOp = childLayout.nodes.find(
        (n) => n.kind === 'OffPageConnector' && n.linkedBoundaryPortId === edge.sourceBoundaryPortId,
      );
      if (srcOp) {
        nextChildEdges.push({
          ...edge,
          id: `${edge.id}-moved`,
          sourceDeviceId: srcOp.deviceId,
          sourcePortIndex: null,
          sourceBoundaryPortId: null,
        });
        continue;
      }
    }

    createdPins += 1;
    const isIncoming = isDst;
    const bpId = `bp-${isIncoming ? 'in' : 'out'}-${Date.now().toString(36)}-${createdPins}`;
    const opId = `op-${bpId}`;
    const signalType = edge.signalType ?? 'Generic';
    const label = edge.wireLabel || edge.label || `${isIncoming ? 'IN' : 'OUT'} ${nextBoundaryPorts.length + 1}`;
    const otherNode = parentLayout.nodes.find(
      (n) => n.deviceId === (isIncoming ? edge.sourceDeviceId : edge.targetDeviceId),
    );
    const otherLabel = otherNode?.label || otherNode?.deviceId || 'EXTERNAL';

    nextBoundaryPorts.push({
      id: bpId,
      label,
      direction: isIncoming ? 'Input' : 'Output',
      signalType,
      wireLabel: edge.wireLabel ?? null,
      offPageNodeId: opId,
      targetLabel: isIncoming ? `DE ${otherLabel}` : `A ${otherLabel}`,
    });

    nextChildNodes.push({
      deviceId: opId,
      x: isIncoming ? 40 : Math.round(rightX),
      y: isIncoming ? inY : outY,
      kind: 'OffPageConnector',
      label,
      offPageDirection: isIncoming ? 'Input' : 'Output',
      offPageTargetLabel: isIncoming ? `DE ${otherLabel}` : `A ${otherLabel}`,
      linkedBoundaryPortId: bpId,
      linkedTopologyId: parentLayout.id ?? 'default',
      signalType,
    });

    if (isIncoming) {
      inY += 84;
      nextParentEdges.push({
        ...edge,
        targetDeviceId: subsystemNodeId,
        targetPortIndex: null,
        targetBoundaryPortId: bpId,
      });
      nextChildEdges.push({
        id: `${edge.id}-in`,
        sourceDeviceId: opId,
        targetDeviceId: nodeId,
        targetPortIndex: edge.targetPortIndex ?? null,
        signalType,
        level: edge.level ?? null,
        label: edge.label ?? null,
        wireLabel: edge.wireLabel ?? null,
      });
    } else {
      outY += 84;
      nextParentEdges.push({
        ...edge,
        sourceDeviceId: subsystemNodeId,
        sourcePortIndex: null,
        sourceBoundaryPortId: bpId,
      });
      nextChildEdges.push({
        id: `${edge.id}-out`,
        sourceDeviceId: nodeId,
        targetDeviceId: opId,
        sourcePortIndex: edge.sourcePortIndex ?? null,
        signalType,
        level: edge.level ?? null,
        label: edge.label ?? null,
        wireLabel: edge.wireLabel ?? null,
      });
    }
  }

  const outSignals = nextBoundaryPorts
    .filter((p) => p.direction === 'Output')
    .map((p) => p.signalType ?? 'Generic');
  const nextParentNodes = parentLayout.nodes
    .filter((n) => n.deviceId !== nodeId)
    .map((n) =>
      n.deviceId === subsystemNodeId
        ? { ...n, boundaryPorts: nextBoundaryPorts }
        : n,
    );

  // Update empty auto summary if applicable.
  const finalParentEdges = nextParentEdges.map((e) =>
    e.sourceDeviceId === subsystemNodeId && !e.aggregatedSummary && outSignals.length > 0
      ? { ...e, aggregatedCount: outSignals.length, aggregatedSummary: formatMacroSignalSummary(outSignals) }
      : e,
  );

  return {
    parentLayout: {
      ...parentLayout,
      nodes: nextParentNodes,
      edges: finalParentEdges,
      updatedAt: now,
    },
    childLayout: {
      ...childLayout,
      nodes: nextChildNodes,
      edges: nextChildEdges,
      updatedAt: now,
    },
    subsystemNodeId,
    createdPins,
  };
}
