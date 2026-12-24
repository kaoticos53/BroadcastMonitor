import type {
  BoundaryMismatch,
  BoundaryPortRef,
  SignalType,
  TopologyLayout,
  TopologyNodePosition,
  TopologySummary,
  TopologyEdge,
} from '../types/broadcast';
import { formatShortSignalLabel } from './signalPalette';

const KNOWN_BRANDS: { pattern: RegExp; brand: string }[] = [
  { pattern: /^(blackmagic design|blackmagic|bmd)\s+/i, brand: 'BLACKMAGIC' },
  { pattern: /^(grass valley|gv)\s+/i, brand: 'GRASS VALLEY' },
  { pattern: /^(pro-?bel|snell)\s+/i, brand: 'PRO-BEL' },
  { pattern: /^cisco\s+/i, brand: 'CISCO' },
  { pattern: /^ssl\s+/i, brand: 'SSL' },
  { pattern: /^tsl\s+/i, brand: 'TSL' },
  { pattern: /^lawo\s+/i, brand: 'LAWO' },
  { pattern: /^sony\s+/i, brand: 'SONY' },
  { pattern: /^aja\s+/i, brand: 'AJA' },
  { pattern: /^evertz\s+/i, brand: 'EVERTZ' },
  { pattern: /^riedel\s+/i, brand: 'RIEDEL' },
  { pattern: /^genelec\s+/i, brand: 'GENELEC' },
  { pattern: /^yamaha\s+/i, brand: 'YAMAHA' },
  { pattern: /^shure\s+/i, brand: 'SHURE' },
  { pattern: /^netgear\s+/i, brand: 'NETGEAR' },
  { pattern: /^arista\s+/i, brand: 'ARISTA' },
  { pattern: /^barco\s+/i, brand: 'BARCO' },
  { pattern: /^ross\s+/i, brand: 'ROSS' },
];

export function deriveBrandAndModel(
  deviceName: string,
  blueprintName?: string | null,
  routerModelName?: string | null,
  explicitBrand?: string | null,
  explicitModel?: string | null,
): { brand: string; model: string } {
  const manualBrand = explicitBrand?.trim();
  const manualModel = explicitModel?.trim();
  if (manualBrand && manualModel) {
    return { brand: manualBrand.toUpperCase(), model: manualModel };
  }

  const candidate = (routerModelName || blueprintName || deviceName || '').trim();
  for (const entry of KNOWN_BRANDS) {
    if (entry.pattern.test(candidate)) {
      const rest = candidate.replace(entry.pattern, '').trim();
      return {
        brand: (manualBrand || entry.brand).toUpperCase(),
        model: manualModel || rest || candidate,
      };
    }
  }

  const parts = candidate.split(/\s+/).filter(Boolean);
  if (parts.length >= 2) {
    return {
      brand: (manualBrand || parts[0]).toUpperCase(),
      model: manualModel || parts.slice(1).join(' '),
    };
  }

  return {
    brand: (manualBrand || 'BROADCAST').toUpperCase(),
    model: manualModel || candidate || 'EQUIPMENT',
  };
}

export function extractBoundaryPortsFromChild(childLayout: TopologyLayout): BoundaryPortRef[] {
  return childLayout.nodes
    .filter((n) => n.kind === 'OffPageConnector')
    .map((n) => ({
      id: (n.linkedBoundaryPortId && n.linkedBoundaryPortId.trim()) || n.deviceId,
      label: (n.label && n.label.trim()) || n.deviceId,
      direction: n.offPageDirection ?? 'Input',
      signalType: n.signalType ?? 'Generic',
      offPageNodeId: n.deviceId,
      targetLabel: n.offPageTargetLabel ?? null,
    }))
    .sort((a, b) =>
      a.direction !== b.direction
        ? a.direction.localeCompare(b.direction)
        : a.label.localeCompare(b.label),
    );
}

export function syncSubsystemBoundaries(
  parentLayout: TopologyLayout,
  subsystemNodeId: string,
  childLayout: TopologyLayout,
): TopologyLayout {
  const extracted = extractBoundaryPortsFromChild(childLayout);
  const updatedNodes = parentLayout.nodes.map((node) =>
    node.deviceId === subsystemNodeId
      ? {
          ...node,
          childTopologyId: childLayout.id ?? node.childTopologyId ?? null,
          boundaryPorts: extracted,
        }
      : node,
  );
  return { ...parentLayout, nodes: updatedNodes };
}

export function materializeMissingOffPageConnectors(
  parentSubsystemNode: TopologyNodePosition,
  childLayout: TopologyLayout,
): { nodes: TopologyNodePosition[]; addedCount: number } {
  const existing = childLayout.nodes;
  const boundaryPorts = parentSubsystemNode.boundaryPorts ?? [];
  if (boundaryPorts.length === 0) {
    return { nodes: existing, addedCount: 0 };
  }

  const linkedIds = new Set(
    existing
      .filter((n) => n.kind === 'OffPageConnector' && n.linkedBoundaryPortId)
      .map((n) => n.linkedBoundaryPortId!.trim()),
  );

  const nonConnectors = existing.filter(
    (n) => n.kind !== 'OffPageConnector' && n.kind !== 'Group',
  );
  const maxX = nonConnectors.length > 0 ? Math.max(...nonConnectors.map((n) => n.x + 280)) : 520;

  let inY = 80;
  let outY = 80;
  for (const n of existing) {
    if (n.kind === 'OffPageConnector') {
      if ((n.offPageDirection ?? 'Input') === 'Input') {
        inY = Math.max(inY, n.y + 84);
      } else {
        outY = Math.max(outY, n.y + 84);
      }
    }
  }

  const additions: TopologyNodePosition[] = [];
  for (const port of boundaryPorts) {
    if (linkedIds.has(port.id)) continue;
    const isInput = port.direction === 'Input';
    const nodeId = port.offPageNodeId || `op-${port.id}`;
    additions.push({
      deviceId: nodeId,
      x: isInput ? 40 : Math.round(maxX + 180),
      y: isInput ? inY : outY,
      kind: 'OffPageConnector',
      label: port.label,
      offPageDirection: port.direction,
      offPageTargetLabel:
        port.targetLabel ||
        (isInput ? `FROM ${parentSubsystemNode.label ?? 'PARENT'}` : `TO ${parentSubsystemNode.label ?? 'PARENT'}`),
      linkedBoundaryPortId: port.id,
      signalType: port.signalType ?? 'Generic',
    });
    if (isInput) inY += 84;
    else outY += 84;
  }

  return {
    nodes: additions.length > 0 ? [...existing, ...additions] : existing,
    addedCount: additions.length,
  };
}

export function validateHierarchyConsistency(
  parentLayout: TopologyLayout,
  childLayoutsById: Map<string, TopologyLayout>,
): BoundaryMismatch[] {
  const mismatches: BoundaryMismatch[] = [];

  for (const node of parentLayout.nodes) {
    if (node.kind !== 'Subsystem' || !node.childTopologyId) continue;
    const child = childLayoutsById.get(node.childTopologyId);
    if (!child) {
      mismatches.push({
        subsystemNodeId: node.deviceId,
        childTopologyId: node.childTopologyId,
        boundaryPortId: node.childTopologyId,
        reason: `Child diagram '${node.childTopologyId}' was not found.`,
      });
      continue;
    }

    const parentPorts = node.boundaryPorts ?? [];
    const childOffPage = child.nodes.filter((n) => n.kind === 'OffPageConnector');
    const parentIds = new Set(parentPorts.map((p) => p.id));
    const childLinkedIds = new Set(
      childOffPage
        .map((n) => n.linkedBoundaryPortId?.trim())
        .filter((v): v is string => Boolean(v)),
    );

    for (const port of parentPorts) {
      if (!childLinkedIds.has(port.id)) {
        mismatches.push({
          subsystemNodeId: node.deviceId,
          childTopologyId: node.childTopologyId,
          boundaryPortId: port.id,
          reason: `Boundary pin '${port.label}' has no matching Off-Page Connector in '${child.name ?? child.id}'.`,
        });
      }
    }

    for (const conn of childOffPage) {
      const refId = conn.linkedBoundaryPortId?.trim();
      if (!refId) {
        mismatches.push({
          subsystemNodeId: node.deviceId,
          childTopologyId: node.childTopologyId,
          boundaryPortId: conn.deviceId,
          reason: `Off-Page Connector '${conn.label ?? conn.deviceId}' is not linked to a parent boundary pin.`,
        });
      } else if (!parentIds.has(refId)) {
        mismatches.push({
          subsystemNodeId: node.deviceId,
          childTopologyId: node.childTopologyId,
          boundaryPortId: refId,
          reason: `Off-Page Connector '${conn.label ?? conn.deviceId}' references unknown parent pin '${refId}'.`,
        });
      }
    }
  }

  return mismatches;
}

export function generateUniqueSubdiagramSlug(
  label: string,
  existingIds: Iterable<string>,
): string {
  const normalized = label
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .toLowerCase()
    .replace(/[^a-z0-9_-]+/g, '-')
    .replace(/^-+|-+$/g, '')
    .slice(0, 56);

  const base = normalized.length > 0 ? normalized : 'subdiagram';
  const taken = new Set<string>();
  for (const id of existingIds) {
    taken.add(id.toLowerCase());
  }

  if (!taken.has(base)) {
    return base;
  }

  for (let i = 2; i < 1000; i++) {
    const candidate = `${base}-${i}`;
    if (!taken.has(candidate)) {
      return candidate;
    }
  }

  return `${base}-${Date.now().toString(36).slice(-4)}`;
}

export interface SheetTreeNode {
  summary: TopologySummary;
  children: SheetTreeNode[];
  depth: number;
}

export function buildSheetTree(summaries: TopologySummary[]): SheetTreeNode[] {
  const byId = new Map<string, TopologySummary>();
  for (const s of summaries) {
    byId.set(s.id, s);
  }

  const childrenMap = new Map<string, TopologySummary[]>();
  const roots: TopologySummary[] = [];

  for (const s of summaries) {
    const parentId = s.parentTopologyId?.trim();
    if (!parentId || parentId === s.id || !byId.has(parentId)) {
      roots.push(s);
    } else {
      const list = childrenMap.get(parentId) ?? [];
      list.push(s);
      childrenMap.set(parentId, list);
    }
  }

  const sortSummaries = (items: TopologySummary[]) =>
    items.sort((a, b) => {
      const aMacro = a.viewLevel === 'Macro' ? 0 : 1;
      const bMacro = b.viewLevel === 'Macro' ? 0 : 1;
      if (aMacro !== bMacro) return aMacro - bMacro;
      const aDefault = a.id === 'default' ? 0 : 1;
      const bDefault = b.id === 'default' ? 0 : 1;
      if (aDefault !== bDefault) return aDefault - bDefault;
      return a.name.localeCompare(b.name);
    });

  sortSummaries(roots);
  for (const list of childrenMap.values()) {
    sortSummaries(list);
  }

  const visited = new Set<string>();
  const buildNode = (summary: TopologySummary, depth: number): SheetTreeNode => {
    visited.add(summary.id);
    const rawChildren = (childrenMap.get(summary.id) ?? []).filter((c) => !visited.has(c.id));
    return {
      summary,
      depth,
      children: rawChildren.map((c) => buildNode(c, depth + 1)),
    };
  };

  const tree = roots.map((r) => buildNode(r, 0));

  // Cycle safety: append any unvisited nodes as top-level entries.
  for (const s of summaries) {
    if (!visited.has(s.id)) {
      tree.push(buildNode(s, 0));
    }
  }

  return tree;
}

export function computeMacroEdgeSummary(
  edge: TopologyEdge,
  nodesById: Map<string, TopologyNodePosition>,
  allEdges: TopologyEdge[],
): string | null {
  const explicit = edge.aggregatedSummary?.trim();
  if (explicit) return explicit;

  const parallel = allEdges.filter(
    (e) => e.sourceDeviceId === edge.sourceDeviceId && e.targetDeviceId === edge.targetDeviceId,
  );
  if (parallel.length >= 2) {
    return formatMacroSignalSummary(parallel.map((e) => e.signalType ?? 'Generic'));
  }

  const srcNode = nodesById.get(edge.sourceDeviceId);
  if (srcNode?.kind === 'Subsystem' && srcNode.boundaryPorts && srcNode.boundaryPorts.length > 0) {
    const outSignals = srcNode.boundaryPorts
      .filter((p) => p.direction === 'Output')
      .map((p) => p.signalType ?? 'Generic');
    if (outSignals.length > 0) {
      return formatMacroSignalSummary(outSignals);
    }
  }

  return formatMacroSignalSummary([edge.signalType ?? 'Generic']);
}

export function formatMacroSignalSummary(signalTypes: SignalType[]): string {
  if (signalTypes.length === 0) return '';
  const counts = new Map<string, number>();
  for (const sig of signalTypes) {
    const label = formatShortSignalLabel(sig);
    counts.set(label, (counts.get(label) ?? 0) + 1);
  }
  return Array.from(counts.entries())
    .sort((a, b) => (b[1] !== a[1] ? b[1] - a[1] : a[0].localeCompare(b[0])))
    .map(([label, count]) => `${count}x ${label}`)
    .join(', ');
}
