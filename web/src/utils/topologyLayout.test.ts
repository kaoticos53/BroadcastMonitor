import { describe, expect, it } from 'vitest';
import type { TopologyEdge, TopologyNodePosition } from '../types/broadcast';
import { computeHierarchicalLayout, inferSignalTypeFromPortMedia } from './topologyLayout';

describe('topologyLayout utilities', () => {
  it('infers signal types from port media pairs', () => {
    expect(inferSignalTypeFromPortMedia('Sdi3G', 'Sdi12G')).toBe('Sdi');
    expect(inferSignalTypeFromPortMedia('Sdi6G', 'Sdi6G')).toBe('Sdi');
    expect(inferSignalTypeFromPortMedia('OpticalSdi', 'Sdi12G')).toBe('Sdi');
    expect(inferSignalTypeFromPortMedia('Sdi12G', 'FiberSt2110')).toBe('St2110');
    expect(inferSignalTypeFromPortMedia('FiberSt2110', 'FiberSt2110')).toBe('St2110');
    expect(inferSignalTypeFromPortMedia('AesAudio', 'Dante')).toBe('AudioAes');
    expect(inferSignalTypeFromPortMedia('Dante', 'Dante')).toBe('AudioDante');
    expect(inferSignalTypeFromPortMedia('Madi', 'Madi')).toBe('Audio');
    expect(inferSignalTypeFromPortMedia('TslUmd', 'TslUmd')).toBe('Tally');
    expect(inferSignalTypeFromPortMedia('Rs422', 'Rs422')).toBe('Control');
    expect(inferSignalTypeFromPortMedia('EthernetControl', 'EthernetControl')).toBe('Ethernet');
    expect(inferSignalTypeFromPortMedia('Genlock', 'Genlock')).toBe('Reference');
    expect(inferSignalTypeFromPortMedia('Ptp', 'Ptp')).toBe('Reference');
    expect(inferSignalTypeFromPortMedia('AcPower', 'AcPower')).toBe('Power');
    expect(inferSignalTypeFromPortMedia('Generic', 'Generic')).toBe('Generic');
  });

  it('orders linear chains left-to-right', () => {
    const nodes: TopologyNodePosition[] = [
      { deviceId: 'cam1', x: 0, y: 0, kind: 'Device' },
      { deviceId: 'router1', x: 0, y: 0, kind: 'Device' },
      { deviceId: 'mv1', x: 0, y: 0, kind: 'Device' },
    ];
    const edges: TopologyEdge[] = [
      { id: 'e1', sourceDeviceId: 'cam1', targetDeviceId: 'router1', signalType: 'Sdi' },
      { id: 'e2', sourceDeviceId: 'router1', targetDeviceId: 'mv1', signalType: 'Sdi' },
    ];

    const positions = computeHierarchicalLayout(nodes, edges);
    expect(positions.get('cam1')!.x).toBeLessThan(positions.get('router1')!.x);
    expect(positions.get('router1')!.x).toBeLessThan(positions.get('mv1')!.x);
  });

  it('handles cyclic graphs safely and skips Group nodes', () => {
    const nodes: TopologyNodePosition[] = [
      { deviceId: 'a', x: 0, y: 0, kind: 'Device' },
      { deviceId: 'b', x: 0, y: 0, kind: 'Device' },
      { deviceId: 'grp1', x: 0, y: 0, kind: 'Group' },
    ];
    const edges: TopologyEdge[] = [
      { id: 'e1', sourceDeviceId: 'a', targetDeviceId: 'b', signalType: 'Sdi' },
      { id: 'e2', sourceDeviceId: 'b', targetDeviceId: 'a', signalType: 'Sdi' },
    ];

    const positions = computeHierarchicalLayout(nodes, edges);
    expect(positions.has('grp1')).toBe(false);
    expect(Number.isFinite(positions.get('a')!.x)).toBe(true);
    expect(Number.isFinite(positions.get('b')!.x)).toBe(true);
  });
});
