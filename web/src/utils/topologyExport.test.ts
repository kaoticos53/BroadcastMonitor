import { describe, expect, it } from 'vitest';
import type { AnyFlowNode } from '../components/topology/types';
import type { TopologyEdge, TopologyNodePosition } from '../types/broadcast';
import {
  buildCableScheduleCsv,
  buildTopologySvgString,
  sanitizeExportFileName,
} from './topologyExport';

describe('topologyExport utilities', () => {
  it('builds UTF-8 BOM CSV cable schedule with rack, patch, wire tag, protocol and live signal', () => {
    const nodesById = new Map<string, TopologyNodePosition>([
      [
        'mtx-1',
        {
          deviceId: 'mtx-1',
          x: 0,
          y: 0,
          kind: 'Device',
          label: 'MATRIZ 20x20',
          rackLocation: 'R-B1',
          patchPanelRef: 'P41',
        },
      ],
      [
        'ic-1',
        {
          deviceId: 'ic-1',
          x: 400,
          y: 0,
          kind: 'Device',
          label: 'INTERCOM TP5024',
          rackLocation: 'R-B2',
          patchPanelRef: 'P12',
        },
      ],
    ]);

    const edges: TopologyEdge[] = [
      {
        id: 'e1',
        sourceDeviceId: 'mtx-1',
        targetDeviceId: 'ic-1',
        sourcePortIndex: 0,
        targetPortIndex: 0,
        signalType: 'Control',
        protocolName: 'PRTP',
        wireLabel: '01-PRTP',
        busGroupId: 'bus-ctrl',
        label: 'Control Intercom',
      },
    ];

    const csv = buildCableScheduleCsv({
      sheetName: 'Estudio 1',
      edges,
      nodesById,
      edgeSignals: {
        e1: {
          sourceDeviceId: 'mtx-1',
          sourcePortIndex: 0,
          signalName: 'CAM-2',
          videoFormat: '1080p50',
          mediaLabel: '3G-SDI',
          presence: 'Present',
          audioChannels: 8,
          audioLevelDbfs: -20,
          syncLocked: true,
          tallyState: 'Off',
          updatedAt: '2026-12-24T00:00:00Z',
        },
      },
    });

    expect(csv.startsWith('\uFEFFWireTag,SignalType,Protocol,BusGroup')).toBe(true);
    expect(csv).toContain('01-PRTP,Control,PRTP,bus-ctrl,MATRIZ 20x20,R-B1,P41,OUT 1,INTERCOM TP5024,R-B2,P12,IN 1,CAM-2,Control Intercom');
  });

  it('builds a self-contained SVG with rooms, equipment blocks, wire tags, and title block', () => {
    const nodes: AnyFlowNode[] = [
      {
        id: 'room-1',
        type: 'group',
        position: { x: 20, y: 20 },
        data: {
          deviceId: 'room-1',
          kind: 'Group',
          name: 'SALA RACK-1',
          health: 'connected',
          activeAlarms: 0,
          criticalAlarms: 0,
          warningAlarms: 0,
          isRootCause: false,
          isImpacted: false,
          isTraced: false,
          isDimmed: false,
          activeRoutesCount: 0,
          lockedRoutesCount: 0,
          tallyStates: [],
          kpis: [],
          totalPortCount: 0,
          videoBankCount: 0,
          activePortFilter: 'all',
          inputPorts: [],
          outputPorts: [],
          roomWidth: 500,
          roomHeight: 300,
        },
      },
      {
        id: 'mtx-1',
        type: 'device',
        position: { x: 60, y: 80 },
        data: {
          deviceId: 'mtx-1',
          kind: 'Device',
          name: 'MATRIZ 20x20',
          rackLocation: 'R-B1',
          patchPanelRef: 'P41',
          brand: 'BLACKMAGIC',
          model: 'SMARTHUB',
          health: 'connected',
          activeAlarms: 0,
          criticalAlarms: 0,
          warningAlarms: 0,
          isRootCause: false,
          isImpacted: false,
          isTraced: false,
          isDimmed: false,
          activeRoutesCount: 0,
          lockedRoutesCount: 0,
          tallyStates: [],
          kpis: [],
          totalPortCount: 1,
          videoBankCount: 0,
          activePortFilter: 'all',
          inputPorts: [],
          outputPorts: [{ index: 0, label: 'SDI OUT 1', handleId: 'out:video:0', group: 'video', isLocked: false }],
        },
      },
    ];

    const svg = buildTopologySvgString({
      sheetName: 'Estudio 1',
      sheetId: 'default',
      viewLevel: 'Detail',
      nodes,
      edges: [],
      nodePositionsById: new Map(),
      busEnabled: true,
    });

    expect(svg).toContain('<svg ');
    expect(svg).toContain('SALA RACK-1');
    expect(svg).toContain('MATRIZ 20x20');
    expect(svg).toContain('R-B1 · P41');
    expect(svg).toContain('BROADCAST MONITOR · SIGNAL FLOW');
    expect(sanitizeExportFileName('Estudio 1 / Rack')).toBe('estudio-1-rack');
  });
});
