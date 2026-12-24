import { describe, expect, it } from 'vitest';
import type { Alarm, Crosspoint, DeviceSummary, SignalEssence, TopologyEdge, TopologyNodePosition } from '../types/broadcast';
import { computeFaultImpact, resolveLivePortSignal, traceSignalPath } from './signalPath';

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

  it('resolves connected source signal name and returns null (Sin señal) for unconnected or LOS ports', () => {
    const srcDev: DeviceSummary = {
      id: 'src1',
      name: 'Fuente 1',
      deviceType: 'SignalSource',
      protocol: 'SimulatedSignalSource',
      endpoint: 'simulated:0',
      connectionState: 'Connected',
      capabilities: ['SignalSourceProvider'],
    };
    const rtrDev = makeDevice('vh1');
    const edges: TopologyEdge[] = [
      {
        id: 'e1',
        sourceDeviceId: 'src1',
        targetDeviceId: 'vh1',
        sourcePortIndex: 0,
        targetPortIndex: 0,
        signalType: 'Sdi',
        level: 'Video',
      },
    ];
    const crosspoints: Record<string, Crosspoint[]> = {
      vh1: [
        {
          deviceId: 'vh1',
          destinationIndex: 0,
          sourceIndex: 0,
          level: 'Video',
          isLocked: false,
          updatedAt: '2026-12-23T00:00:00Z',
        },
        {
          deviceId: 'vh1',
          destinationIndex: 1,
          sourceIndex: 1,
          level: 'Video',
          isLocked: false,
          updatedAt: '2026-12-23T00:00:00Z',
        },
      ],
    };
    const essences: Record<string, SignalEssence[]> = {
      src1: [
        {
          sourceDeviceId: 'src1',
          sourcePortIndex: 0,
          signalName: 'CAM ESTUDIO 1',
          videoFormat: '1080p50',
          mediaLabel: '3G-SDI',
          presence: 'Present',
          audioChannels: 8,
          audioLevelDbfs: -20,
          syncLocked: true,
          tallyState: 'Off',
          updatedAt: '2026-12-23T00:00:00Z',
        },
      ],
    };

    const ctx = {
      edges,
      crosspointsByDevice: crosspoints,
      devicesById: new Map([
        ['src1', srcDev],
        ['vh1', rtrDev],
      ]),
      virtualNodesById: new Map(),
      signalEssencesByDevice: essences,
    };

    expect(resolveLivePortSignal(ctx, 'src1', 'Output', 'Video', 0)).toEqual({
      signalName: 'CAM ESTUDIO 1',
      isLos: false,
      isOrigin: true,
    });
    expect(resolveLivePortSignal(ctx, 'vh1', 'Input', 'Video', 0)).toEqual({
      signalName: 'CAM ESTUDIO 1',
      isLos: false,
      isOrigin: false,
    });
    expect(resolveLivePortSignal(ctx, 'vh1', 'Output', 'Video', 0)).toEqual({
      signalName: 'CAM ESTUDIO 1',
      isLos: false,
      isOrigin: false,
    });
    expect(resolveLivePortSignal(ctx, 'vh1', 'Input', 'Video', 1)).toEqual({
      signalName: null,
      isLos: false,
      isOrigin: false,
    });
    expect(resolveLivePortSignal(ctx, 'vh1', 'Output', 'Video', 1)).toEqual({
      signalName: null,
      isLos: false,
      isOrigin: false,
    });

    const losCtx = {
      ...ctx,
      signalEssencesByDevice: {
        src1: [{ ...essences.src1[0], presence: 'LossOfSignal' as const, syncLocked: false }],
      },
    };
    expect(resolveLivePortSignal(losCtx, 'vh1', 'Output', 'Video', 0)).toEqual({
      signalName: null,
      isLos: true,
      isOrigin: false,
    });
  });

  it('prefers healthy live SignalEssence over stale backend isLostOrImpacted while honoring rootCauseNodeIds', () => {
    const srcDev: DeviceSummary = {
      id: 'cam1',
      name: 'CAM 1',
      deviceType: 'SignalSource',
      protocol: 'SimulatedSignalSource',
      endpoint: 'simulated:0',
      connectionState: 'Connected',
      capabilities: ['SignalSourceProvider'],
    };
    const rtrDev = makeDevice('mtx1');
    const edges: TopologyEdge[] = [
      {
        id: 'e-cam-mtx',
        sourceDeviceId: 'cam1',
        targetDeviceId: 'mtx1',
        sourcePortIndex: 0,
        targetPortIndex: 0,
        signalType: 'Sdi',
        level: 'Video',
      },
    ];
    const essences: Record<string, SignalEssence[]> = {
      cam1: [
        {
          sourceDeviceId: 'cam1',
          sourcePortIndex: 0,
          signalName: 'CAM 1',
          videoFormat: '1080p50',
          mediaLabel: '3G-SDI',
          presence: 'Present',
          audioChannels: 8,
          audioLevelDbfs: -20,
          syncLocked: true,
          tallyState: 'Off',
          updatedAt: '2026-12-23T00:00:00Z',
        },
      ],
    };

    const baseCtx = {
      edges,
      crosspointsByDevice: {},
      devicesById: new Map([
        ['cam1', srcDev],
        ['mtx1', rtrDev],
      ]),
      virtualNodesById: new Map(),
      signalEssencesByDevice: essences,
      resolvedPortLabelsByDevice: {
        cam1: [
          {
            deviceId: 'cam1',
            direction: 'Output' as const,
            level: 'Video',
            portIndex: 0,
            fixedLabel: 'CAM 1',
            mode: 'Fixed' as const,
            effectiveLabel: 'CAM 1',
            isLostOrImpacted: true, // stale backend flag
          },
        ],
      },
    };

    expect(resolveLivePortSignal(baseCtx, 'mtx1', 'Input', 'Video', 0)).toEqual({
      signalName: 'CAM 1',
      isLos: false,
      isOrigin: false,
    });

    expect(
      resolveLivePortSignal(
        { ...baseCtx, rootCauseNodeIds: new Set(['mtx1']) },
        'mtx1',
        'Input',
        'Video',
        0,
      ),
    ).toEqual({
      signalName: null,
      isLos: true,
      isOrigin: false,
    });

    expect(
      resolveLivePortSignal(
        {
          ...baseCtx,
          signalEssencesByDevice: {
            cam1: [{ ...essences.cam1[0], presence: 'LossOfSignal' as const }],
          },
        },
        'mtx1',
        'Input',
        'Video',
        0,
      ),
    ).toEqual({
      signalName: null,
      isLos: true,
      isOrigin: false,
    });
  });

  it('propagates cross-sheet signal names from edgeSignals and tracedSourceLabel onto child EquipmentBlock ports', () => {
    const mtx = makeDevice('mtx-child');
    const edges: TopologyEdge[] = [
      {
        id: 'e-opc-to-mtx',
        sourceDeviceId: 'opc-in-1',
        targetDeviceId: 'mtx-child',
        targetPortIndex: 0,
        signalType: 'Sdi',
        level: 'Video',
      },
    ];

    const ctx = {
      edges,
      crosspointsByDevice: {
        'mtx-child': [
          {
            deviceId: 'mtx-child',
            destinationIndex: 2,
            sourceIndex: 0,
            level: 'Video',
            isLocked: false,
            updatedAt: '2026-12-23T00:00:00Z',
          },
        ],
      },
      devicesById: new Map([['mtx-child', mtx]]),
      virtualNodesById: new Map([
        [
          'opc-in-1',
          {
            deviceId: 'opc-in-1',
            x: 0,
            y: 0,
            kind: 'OffPageConnector' as const,
            label: 'SDI IN 1',
            offPageDirection: 'Input' as const,
          },
        ],
      ]),
      edgeSignals: {
        'e-opc-to-mtx': {
          sourceDeviceId: 'cam-2',
          sourcePortIndex: 0,
          signalName: 'CAM-2',
          videoFormat: '1080p50',
          mediaLabel: '3G-SDI',
          presence: 'Present' as const,
          audioChannels: 8,
          audioLevelDbfs: -20,
          syncLocked: true,
          tallyState: 'Off' as const,
          updatedAt: '2026-12-23T00:00:00Z',
        },
      },
    };

    expect(resolveLivePortSignal(ctx, 'mtx-child', 'Input', 'Video', 0)).toEqual({
      signalName: 'CAM-2',
      isLos: false,
      isOrigin: false,
    });
    expect(resolveLivePortSignal(ctx, 'mtx-child', 'Output', 'Video', 2)).toEqual({
      signalName: 'CAM-2',
      isLos: false,
      isOrigin: false,
    });
  });
});
