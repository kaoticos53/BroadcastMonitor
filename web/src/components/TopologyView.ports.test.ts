import { describe, expect, it } from 'vitest';
import type {
  DeviceBlueprint,
  DeviceSummary,
  RouterConfigurationSnapshot,
  RouterPort,
} from '../types/broadcast';
import { buildDevicePorts, formatPortConnectorPill } from './TopologyView';

const VIDEOHUB_40X40_DEVICE: DeviceSummary = {
  id: 'matriz-1',
  name: 'Blackmagic Videohub 40x40 12G',
  deviceType: 'VideoRouter',
  protocol: 'SimulatedRouter',
  endpoint: 'simulated:0',
  connectionState: 'Connected',
  capabilities: ['RouterControl', 'RouterLockControl', 'RouterConfigurationControl'],
};

const VIDEOHUB_40X40_CONFIG: RouterConfigurationSnapshot = {
  deviceId: 'matriz-1',
  modelName: 'Blackmagic Videohub 40x40 12G',
  protocolVersion: '2.8',
  takeMode: false,
  outputTakeModes: {},
  videoInputStatuses: Object.fromEntries(Array.from({ length: 40 }, (_, i) => [String(i), 'Bnc'])),
  videoOutputStatuses: Object.fromEntries(Array.from({ length: 40 }, (_, i) => [String(i), 'Bnc'])),
  serialPortDirections: { 0: 'Auto' },
  videoOutputLocks: {},
  monitoringOutputLocks: {},
  serialPortLocks: {},
  initialDumpCompleted: true,
  updatedAt: '2026-12-23T00:00:00Z',
};

const VIDEOHUB_40X40_BLUEPRINT: DeviceBlueprint = {
  id: 'bmd-videohub-40x40-12g',
  name: 'Blackmagic Videohub 40x40 12G',
  role: 'Mcr',
  driverType: 'Videohub',
  controlTransport: 'Tcp',
  defaultPort: 9990,
  controlProtocol: 'Videohub Text Protocol v2.8 (TCP)',
  description: '2 RU 40x40 12G-SDI MCR router',
  configurationGuide: '',
  ports: [
    ...Array.from({ length: 40 }, (_, i) => ({
      index: i,
      label: `SDI IN ${i + 1}`,
      direction: 'Input' as const,
      mediaType: 'Sdi12G' as const,
      protocolName: '12G-SDI',
    })),
    ...Array.from({ length: 40 }, (_, i) => ({
      index: i,
      label: `SDI OUT ${i + 1}`,
      direction: 'Output' as const,
      mediaType: 'Sdi12G' as const,
      protocolName: '12G-SDI',
    })),
    {
      index: 41,
      label: 'RS-422 1',
      direction: 'Output',
      mediaType: 'Rs422',
      protocolName: 'RS-422 / Sony 9-Pin (DB9 D-Sub)',
    },
  ],
  operations: [],
};

describe('TopologyView RS-422 DB9 connector handling', () => {
  it('assigns BNC to video SDI ports and DB9 (never BNC) to RS-422 output on a 40x40 Videohub', () => {
    const ports: RouterPort[] = [
      ...Array.from({ length: 40 }, (_, i) => ({
        index: i,
        label: `SDI IN ${i + 1}`,
        direction: 'Input' as const,
        level: 'Video',
        isLocked: false,
      })),
      ...Array.from({ length: 40 }, (_, i) => ({
        index: i,
        label: `SDI OUT ${i + 1}`,
        direction: 'Output' as const,
        level: 'Video',
        isLocked: false,
      })),
      {
        index: 0,
        label: 'RS-422 1',
        direction: 'Output',
        level: 'Serial',
        isLocked: false,
      },
    ];

    const result = buildDevicePorts(
      VIDEOHUB_40X40_DEVICE,
      { 'matriz-1': ports },
      {},
      {},
      VIDEOHUB_40X40_BLUEPRINT,
      VIDEOHUB_40X40_CONFIG,
    );

    const videoInputs = result.inputPorts.filter((p) => p.group === 'video');
    expect(videoInputs).toHaveLength(40);
    expect(formatPortConnectorPill(videoInputs[0].hardwareStatus, videoInputs[0].mediaType)?.text).toBe(
      'BNC',
    );

    const serialOutputs = result.outputPorts.filter((p) => p.group === 'serial');
    expect(serialOutputs).toHaveLength(1);
    expect(serialOutputs[0].mediaType).toBe('Rs422');
    expect(serialOutputs[0].hardwareStatus).toBeUndefined();
    const serialPill = formatPortConnectorPill(
      serialOutputs[0].hardwareStatus,
      serialOutputs[0].mediaType,
    );
    expect(serialPill?.text).toBe('DB9');
    expect(serialPill?.cls).toBe('port-hw-db9');
  });

  it('defensively groups Serial Input at index 0 separately with in-ser-0 handle and DB9 pill', () => {
    const ports: RouterPort[] = [
      { index: 0, label: 'SDI IN 1', direction: 'Input', level: 'Video', isLocked: false },
      { index: 0, label: 'RS-422 1', direction: 'Input', level: 'Serial', isLocked: false },
      { index: 0, label: 'SDI OUT 1', direction: 'Output', level: 'Video', isLocked: false },
      { index: 0, label: 'RS-422 1', direction: 'Output', level: 'Serial', isLocked: false },
    ];

    const result = buildDevicePorts(
      VIDEOHUB_40X40_DEVICE,
      { 'matriz-1': ports },
      {},
      {},
      VIDEOHUB_40X40_BLUEPRINT,
      VIDEOHUB_40X40_CONFIG,
    );

    const serialInput = result.inputPorts.find((p) => p.label === 'RS-422 1');
    expect(serialInput).toBeDefined();
    expect(serialInput?.group).toBe('serial');
    expect(serialInput?.handleId).toBe('in-ser-0');
    expect(serialInput?.mediaType).toBe('Rs422');
    expect(serialInput?.hardwareStatus).toBeUndefined();
    expect(formatPortConnectorPill(serialInput?.hardwareStatus, serialInput?.mediaType)?.text).toBe(
      'DB9',
    );
  });

  it('always renders DB9 for Rs422/Rs232 even if a Bnc hardware status is passed', () => {
    expect(formatPortConnectorPill('Bnc', 'Rs422')?.text).toBe('DB9');
    expect(formatPortConnectorPill('Optical', 'Rs422')?.text).toBe('DB9');
    expect(formatPortConnectorPill('Bnc', 'Rs232')?.text).toBe('DB9');
    expect(formatPortConnectorPill('Bnc', 'Sdi12G')?.text).toBe('BNC');
    expect(formatPortConnectorPill('Optical', 'OpticalSdi')?.text).toBe('OPT');
    expect(formatPortConnectorPill('None', 'Sdi12G')?.text).toBe('NONE');
    expect(formatPortConnectorPill(undefined, undefined)).toBeNull();
  });
});
