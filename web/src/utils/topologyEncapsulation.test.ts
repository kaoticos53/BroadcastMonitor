import { describe, expect, it } from 'vitest';
import type { TopologyLayout } from '../types/broadcast';
import {
  encapsulateSelectionIntoSubsystem,
  findContainingRoom,
  findDropSubsystem,
  moveNodeIntoSubsystem,
} from './topologyEncapsulation';

describe('topologyEncapsulation utilities', () => {
  it('encapsulates selected nodes conserving internal, incoming, outgoing, and external edges', () => {
    const parent: TopologyLayout = {
      id: 'estudio-1',
      name: 'Estudio 1',
      viewLevel: 'Macro',
      updatedAt: '2026-12-23T00:00:00Z',
      nodes: [
        { deviceId: 'cam-1', x: 100, y: 100, kind: 'Device', label: 'CAM 1' },
        { deviceId: 'mtx-1', x: 400, y: 100, kind: 'Device', label: 'MATRIZ' },
        { deviceId: 'da-1', x: 700, y: 100, kind: 'Device', label: 'DA SDI' },
        { deviceId: 'mv-1', x: 1000, y: 100, kind: 'Device', label: 'MULTIVIEWER' },
      ],
      edges: [
        { id: 'e-in', sourceDeviceId: 'cam-1', targetDeviceId: 'mtx-1', targetPortIndex: 2, signalType: 'Sdi', wireLabel: '01-HD' },
        { id: 'e-int', sourceDeviceId: 'mtx-1', targetDeviceId: 'da-1', sourcePortIndex: 0, targetPortIndex: 0, signalType: 'Sdi', wireLabel: '02-HD' },
        { id: 'e-out', sourceDeviceId: 'da-1', targetDeviceId: 'mv-1', sourcePortIndex: 1, targetPortIndex: 0, signalType: 'AudioDante', wireLabel: '01-DNT' },
      ],
    };

    const res = encapsulateSelectionIntoSubsystem(parent, ['mtx-1', 'da-1'], {
      label: 'COFRE DIST-1',
      childTopologyId: 'cofre-dist-1',
      subsystemNodeId: 'sub-cofre',
    });

    expect(res.createdPins).toBe(2);
    expect(res.parentLayout.nodes.map((n) => n.deviceId).sort()).toEqual(['cam-1', 'mv-1', 'sub-cofre']);
    const sub = res.parentLayout.nodes.find((n) => n.deviceId === 'sub-cofre')!;
    expect(sub.boundaryPorts).toHaveLength(2);
    expect(sub.boundaryPorts!.some((p) => p.direction === 'Input' && p.wireLabel === '01-HD')).toBe(true);
    expect(sub.boundaryPorts!.some((p) => p.direction === 'Output' && p.signalType === 'AudioDante')).toBe(true);

    // Parent edges redirected to subsystem boundary pins.
    const parentIn = res.parentLayout.edges.find((e) => e.id === 'e-in')!;
    expect(parentIn.targetDeviceId).toBe('sub-cofre');
    expect(parentIn.targetBoundaryPortId).toBeTruthy();

    const parentOut = res.parentLayout.edges.find((e) => e.id === 'e-out')!;
    expect(parentOut.sourceDeviceId).toBe('sub-cofre');
    expect(parentOut.sourceBoundaryPortId).toBeTruthy();

    // Child has 2 moved devices + 2 OffPageConnectors + 3 edges (internal + in + out).
    expect(res.childLayout.nodes).toHaveLength(4);
    expect(res.childLayout.edges).toHaveLength(3);
    expect(res.childLayout.edges.some((e) => e.id === 'e-int')).toBe(true);
    expect(res.childLayout.edges.some((e) => e.wireLabel === '01-HD' && e.targetPortIndex === 2)).toBe(true);
  });

  it('moves an existing node into a subsystem converting external links to boundary pins', () => {
    const parent: TopologyLayout = {
      id: 'estudio-1',
      name: 'Estudio 1',
      viewLevel: 'Macro',
      updatedAt: '2026-12-23T00:00:00Z',
      nodes: [
        { deviceId: 'cam-1', x: 100, y: 100, kind: 'Device', label: 'CAM 1' },
        { deviceId: 'sw-1', x: 400, y: 100, kind: 'Device', label: 'SW DANTE' },
        { deviceId: 'sub-rack', x: 700, y: 100, kind: 'Subsystem', label: 'RACK-1', childTopologyId: 'rack-1', boundaryPorts: [] },
      ],
      edges: [
        { id: 'e1', sourceDeviceId: 'cam-1', targetDeviceId: 'sw-1', signalType: 'AudioDante', wireLabel: '01-DNT' },
      ],
    };

    const child: TopologyLayout = {
      id: 'rack-1',
      name: 'RACK-1',
      parentTopologyId: 'estudio-1',
      viewLevel: 'Detail',
      updatedAt: '2026-12-23T00:00:00Z',
      nodes: [{ deviceId: 'mtx-1', x: 280, y: 100, kind: 'Device', label: 'MATRIZ' }],
      edges: [],
    };

    const res = moveNodeIntoSubsystem(parent, child, 'sw-1', 'sub-rack');
    expect(res.createdPins).toBe(1);
    expect(res.parentLayout.nodes.some((n) => n.deviceId === 'sw-1')).toBe(false);
    expect(res.parentLayout.edges[0].targetDeviceId).toBe('sub-rack');
    expect(res.childLayout.nodes.some((n) => n.deviceId === 'sw-1')).toBe(true);
    expect(res.childLayout.nodes.some((n) => n.kind === 'OffPageConnector')).toBe(true);
  });

  it('detects containing room (smallest nested wins) and drop subsystem', () => {
    const rooms = [
      { id: 'outer', x: 0, y: 0, width: 800, height: 600 },
      { id: 'inner', x: 100, y: 100, width: 300, height: 200 },
    ];
    expect(findContainingRoom({ x: 150, y: 150 }, rooms)).toBe('inner');
    expect(findContainingRoom({ x: 600, y: 400 }, rooms)).toBe('outer');
    expect(findContainingRoom({ x: 950, y: 100 }, rooms)).toBeNull();

    const subs = [{ id: 'sub-1', x: 200, y: 100, width: 280, height: 160 }];
    expect(findDropSubsystem({ x: 300, y: 150 }, subs, 'dev-1')).toBe('sub-1');
    expect(findDropSubsystem({ x: 300, y: 150 }, subs, 'sub-1')).toBeNull();
  });
});
