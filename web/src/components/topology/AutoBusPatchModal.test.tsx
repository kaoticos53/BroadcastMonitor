import { fireEvent, render, screen } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { AutoBusPatchModal } from './AutoBusPatchModal';
import type { DeviceBlueprint, TopologyNodePosition } from '../../types/broadcast';

const nodes: TopologyNodePosition[] = [
  { deviceId: 'mtx-a', x: 0, y: 0, kind: 'Device', label: 'MATRIZ A' },
  { deviceId: 'mtx-b', x: 400, y: 0, kind: 'Device', label: 'MATRIZ B' },
];

const bpA: DeviceBlueprint = {
  id: 'bp-a',
  name: 'Matriz A',
  role: 'Mcr',
  driverType: 'Videohub',
  controlTransport: 'Tcp',
  defaultPort: 9990,
  controlProtocol: 'Videohub',
  description: '',
  ports: Array.from({ length: 4 }, (_, i) => ({
    index: i,
    label: `SDI OUT ${i + 1}`,
    direction: 'Output' as const,
    mediaType: 'Sdi3G' as const,
  })),
};

const bpB: DeviceBlueprint = {
  id: 'bp-b',
  name: 'Matriz B',
  role: 'Mcr',
  driverType: 'Videohub',
  controlTransport: 'Tcp',
  defaultPort: 9990,
  controlProtocol: 'Videohub',
  description: '',
  ports: Array.from({ length: 4 }, (_, i) => ({
    index: i,
    label: `SDI IN ${i + 1}`,
    direction: 'Input' as const,
    mediaType: 'Sdi3G' as const,
  })),
};

describe('AutoBusPatchModal', () => {
  it('generates sequential wire tags and shared busGroupId for N port pairs', () => {
    const onApplyEdges = vi.fn();
    const onClose = vi.fn();

    render(
      <AutoBusPatchModal
        open
        nodes={nodes}
        portsDisplayByDevice={new Map()}
        blueprintsByDeviceId={
          new Map([
            ['mtx-a', bpA],
            ['mtx-b', bpB],
          ])
        }
        onClose={onClose}
        onApplyEdges={onApplyEdges}
      />,
    );

    expect(screen.getByText('Auto-Bus / Patch Multi-Puerto')).toBeInTheDocument();
    expect(screen.getByText('0101-HD')).toBeInTheDocument();
    expect(screen.getByText('0104-HD')).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: /Crear 4 conexiones en Bus/i }));

    expect(onApplyEdges).toHaveBeenCalledTimes(1);
    const created = onApplyEdges.mock.calls[0][0];
    expect(created).toHaveLength(4);
    expect(created[0].wireLabel).toBe('0101-HD');
    expect(created[3].wireLabel).toBe('0104-HD');
    expect(created[0].busGroupId).toBe('bus-mtx-a-mtx-b');
    expect(created[0].sourcePortIndex).toBe(0);
    expect(created[3].targetPortIndex).toBe(3);
  });
});
