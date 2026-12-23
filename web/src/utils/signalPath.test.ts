import { describe, expect, it } from 'vitest';
import type { Alarm, Crosspoint, DeviceSummary, TopologyEdge, TopologyNodePosition } from '../types/broadcast';
import { computeFaultImpact, traceSignalPath } from './signalPath';

function makeDevice(id: string): DeviceSummary {
  return {
    id,
    name: id,
    deviceType: 'VideoRouter',
    protocol: 'Videohub',
    endpoint: '127.0.0.1:9990',
    connectionState: 'Connected',
    capabilities: ['RouterControl'],
  };
}

describe('signalPath utilities', () => {
  it('traces multi-hop signal path across routed crosspoints and ignores unrouted outputs', () => {
    const edges: TopologyEdge[] = [
      {
        id: 'e-cam-rtr',
        sourceDeviceId: 'cam1',
        targetDeviceId: 'router1',
        sourcePortIndex: 0,
        targetPortIndex: 0,
        signalType: 'Sdi',
        level: 'Video',
      },
      {
        id: 'e-rtr-mv',
        sourceDeviceId: 'router1',
        targetDeviceId: 'mv1',
        sourcePortIndex: 1,
        targetPortIndex: 0,
        signalType: 'Sdi',
        level: 'Video',
      },
      {
        id: 'e-rtr-rec',
        sourceDeviceId: 'router1',
        targetDeviceId: 'rec1',
        sourcePortIndex: 2,
        targetPortIndex: 0,
        signalType: 'Sdi',
        level: 'Video',
      },
    ];

    const crosspoints: Record<string, Crosspoint[]> = {
      router1: [
        {
          deviceId: 'router1',
          destinationIndex: 1,
          sourceIndex: 0,
          level: 'Video',
          isLocked: false,
          updatedAt: '2026-12-22T00:00:00Z',
        },
        {
          deviceId: 'router1',
          destinationIndex: 2,
          sourceIndex: 5,
          level: 'Video',
          isLocked: false,
          updatedAt: '2026-12-22T00:00:00Z',
        },
      ],
    };

    const result = traceSignalPath(edges, crosspoints, {}, {
      kind: 'node',
      nodeId: 'cam1',
      portIndex: 0,
      isOutputPort: true,
      level: 'Video',
    });

    expect(result.nodeIds.has('cam1')).toBe(true);
    expect(result.nodeIds.has('router1')).toBe(true);
    expect(result.nodeIds.has('mv1')).toBe(true);
    expect(result.nodeIds.has('rec1')).toBe(false);
    expect(result.edgeIds.has('e-cam-rtr')).toBe(true);
    expect(result.edgeIds.has('e-rtr-mv')).toBe(true);
    expect(result.edgeIds.has('e-rtr-rec')).toBe(false);
  });

  it('propagates fault impact through Power and SDI edges while excluding Control', () => {
    const nodes: TopologyNodePosition[] = [
      { deviceId: 'ups1', x: 0, y: 0, kind: 'Device' },
      { deviceId: 'router1', x: 200, y: 0, kind: 'Device' },
      { deviceId: 'mv1', x: 400, y: 0, kind: 'Device' },
      { deviceId: 'panel1', x: 200, y: 200, kind: 'Device' },
    ];
    const edges: TopologyEdge[] = [
      { id: 'e-pwr', sourceDeviceId: 'ups1', targetDeviceId: 'router1', signalType: 'Power' },
      { id: 'e-sdi', sourceDeviceId: 'router1', targetDeviceId: 'mv1', signalType: 'Sdi' },
      { id: 'e-ctrl', sourceDeviceId: 'ups1', targetDeviceId: 'panel1', signalType: 'Control' },
    ];
    const devices = [makeDevice('ups1'), makeDevice('router1'), makeDevice('mv1'), makeDevice('panel1')];
    const alarms: Alarm[] = [
      {
        id: 'a1',
        deviceId: 'ups1',
        code: 'UPS_FAIL',
        severity: 'Critical',
        message: 'Power lost',
        state: 'Active',
        raisedAt: '2026-12-22T00:00:00Z',
      },
    ];

    const impact = computeFaultImpact(nodes, edges, devices, alarms, {});
    expect(impact.rootCauseNodeIds.has('ups1')).toBe(true);
    expect(impact.impactedNodeIds.has('router1')).toBe(true);
    expect(impact.impactedNodeIds.has('mv1')).toBe(true);
    expect(impact.impactedNodeIds.has('panel1')).toBe(false);
    expect(impact.impactedEdgeIds.has('e-pwr')).toBe(true);
    expect(impact.impactedEdgeIds.has('e-sdi')).toBe(true);
    expect(impact.impactedEdgeIds.has('e-ctrl')).toBe(false);
  });
});
