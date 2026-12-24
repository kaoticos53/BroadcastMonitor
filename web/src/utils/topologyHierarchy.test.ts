import { describe, expect, it } from 'vitest';
import type { TopologyEdge, TopologyLayout, TopologyNodePosition, TopologySummary } from '../types/broadcast';
import {
  buildSheetTree,
  computeMacroEdgeSummary,
  deriveBrandAndModel,
  extractBoundaryPortsFromChild,
  formatMacroSignalSummary,
  generateUniqueSubdiagramSlug,
  materializeMissingOffPageConnectors,
  syncSubsystemBoundaries,
  validateHierarchyConsistency,
} from './topologyHierarchy';

describe('topologyHierarchy utilities', () => {
  it('derives normalized brand and model pairs with manual override precedence', () => {
    expect(deriveBrandAndModel('Blackmagic Videohub 20x20 12G')).toEqual({
      brand: 'BLACKMAGIC',
      model: 'Videohub 20x20 12G',
    });
    expect(deriveBrandAndModel('Switch Dante-1', 'Cisco CBS-350-24P')).toEqual({
      brand: 'CISCO',
      model: 'CBS-350-24P',
    });
    expect(deriveBrandAndModel('Mix Audio', null, null, 'ssl', 'S-300')).toEqual({
      brand: 'SSL',
      model: 'S-300',
    });
  });

  it('extracts, syncs, materializes, and validates parent/child boundary connectors', () => {
    const parent: TopologyLayout = {
      id: 'estudio-1',
      name: 'Estudio 1',
      viewLevel: 'Macro',
      updatedAt: '2026-12-23T00:00:00Z',
      nodes: [
        {
          deviceId: 'sub-rack-1',
          x: 200,
          y: 120,
          kind: 'Subsystem',
          label: 'SALA DE RACK-1',
          childTopologyId: 'rack-1',
          boundaryPorts: [
            { id: 'bp-1', label: 'CAM 1', direction: 'Input', signalType: 'Sdi' },
            { id: 'bp-2', label: 'DANTE TX', direction: 'Output', signalType: 'AudioDante' },
          ],
        },
      ],
      edges: [],
    };

    const child: TopologyLayout = {
      id: 'rack-1',
      name: 'Sala de Rack-1',
      parentTopologyId: 'estudio-1',
      viewLevel: 'Detail',
      updatedAt: '2026-12-23T00:00:00Z',
      nodes: [
        {
          deviceId: 'op-1',
          x: 40,
          y: 100,
          kind: 'OffPageConnector',
          label: 'CAM 1',
          offPageDirection: 'Input',
          linkedBoundaryPortId: 'bp-1',
          signalType: 'Sdi',
        },
      ],
      edges: [],
    };

    const mismatches = validateHierarchyConsistency(parent, new Map([['rack-1', child]]));
    expect(mismatches).toHaveLength(1);
    expect(mismatches[0].boundaryPortId).toBe('bp-2');

    const materialized = materializeMissingOffPageConnectors(
      parent.nodes[0] as TopologyNodePosition,
      child,
    );
    expect(materialized.addedCount).toBe(1);
    const updatedChild: TopologyLayout = { ...child, nodes: materialized.nodes };

    expect(validateHierarchyConsistency(parent, new Map([['rack-1', updatedChild]]))).toHaveLength(0);

    const extracted = extractBoundaryPortsFromChild(updatedChild);
    expect(extracted).toHaveLength(2);

    const syncedParent = syncSubsystemBoundaries(parent, 'sub-rack-1', updatedChild);
    expect(syncedParent.nodes[0].boundaryPorts).toHaveLength(2);
  });

  it('formats macro trunk summaries grouped by count and signal label', () => {
    expect(formatMacroSignalSummary(['Sdi', 'Sdi', 'AudioDante', 'Sdi'])).toBe('3x HD-SDI, 1x Dante');
  });

  it('generates clean, unique subdiagram slugs from Spanish labels and resolves collisions', () => {
    expect(generateUniqueSubdiagramSlug('Plató Est-1', [])).toBe('plato-est-1');
    expect(generateUniqueSubdiagramSlug('Cofre Distribución / Audio #1', [])).toBe(
      'cofre-distribucion-audio-1',
    );
    expect(generateUniqueSubdiagramSlug('   !!!   ', [])).toBe('subdiagram');
    expect(
      generateUniqueSubdiagramSlug('SALA DE RACK-1', ['sala-de-rack-1', 'SALA-DE-RACK-1-2']),
    ).toBe('sala-de-rack-1-3');
  });

  it('builds a cycle-safe hierarchical sheet tree sorting Macro roots first', () => {
    const now = '2026-12-23T00:00:00Z';
    const summaries: TopologySummary[] = [
      { id: 'cofre-1', name: 'Cofre 1', nodeCount: 2, edgeCount: 1, updatedAt: now, parentTopologyId: 'rack-1', viewLevel: 'Detail' },
      { id: 'default', name: 'Default', nodeCount: 3, edgeCount: 2, updatedAt: now, viewLevel: 'Detail' },
      { id: 'rack-1', name: 'Sala Rack-1', nodeCount: 4, edgeCount: 3, updatedAt: now, parentTopologyId: 'estudio-1', viewLevel: 'Detail' },
      { id: 'estudio-1', name: 'Estudio 1', nodeCount: 2, edgeCount: 1, updatedAt: now, viewLevel: 'Macro' },
      { id: 'orphan-a', name: 'Orphan A', nodeCount: 0, edgeCount: 0, updatedAt: now, parentTopologyId: 'orphan-b', viewLevel: 'Detail' },
      { id: 'orphan-b', name: 'Orphan B', nodeCount: 0, edgeCount: 0, updatedAt: now, parentTopologyId: 'orphan-a', viewLevel: 'Detail' },
    ];

    const tree = buildSheetTree(summaries);
    expect(tree[0].summary.id).toBe('estudio-1');
    expect(tree[0].children[0].summary.id).toBe('rack-1');
    expect(tree[0].children[0].children[0].summary.id).toBe('cofre-1');
    expect(tree[0].children[0].children[0].depth).toBe(2);
    expect(tree[1].summary.id).toBe('default');
    expect(tree.length).toBeGreaterThanOrEqual(3);
  });

  it('computes macro edge summary from explicit text, parallel edges, or subsystem outputs', () => {
    const nodesById = new Map<string, TopologyNodePosition>([
      [
        'sub-a',
        {
          deviceId: 'sub-a',
          x: 0,
          y: 0,
          kind: 'Subsystem',
          boundaryPorts: [
            { id: 'p1', label: 'PGM', direction: 'Output', signalType: 'Sdi' },
            { id: 'p2', label: 'PVW', direction: 'Output', signalType: 'Sdi' },
            { id: 'p3', label: 'DNT', direction: 'Output', signalType: 'AudioDante' },
          ],
        },
      ],
    ]);

    const explicit: TopologyEdge = { id: 'e1', sourceDeviceId: 'sub-a', targetDeviceId: 'sub-b', aggregatedSummary: '24x HD-SDI' };
    expect(computeMacroEdgeSummary(explicit, nodesById, [explicit])).toBe('24x HD-SDI');

    const auto: TopologyEdge = { id: 'e2', sourceDeviceId: 'sub-a', targetDeviceId: 'sub-b', signalType: 'Sdi' };
    expect(computeMacroEdgeSummary(auto, nodesById, [auto])).toBe('2x HD-SDI, 1x Dante');
  });
});
