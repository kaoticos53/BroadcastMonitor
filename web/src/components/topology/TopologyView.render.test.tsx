import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { beforeAll, beforeEach, describe, expect, it, vi } from 'vitest';
import type { DeviceSummary, TopologyLayout } from '../../types/broadcast';
import { TopologyView } from './TopologyView';

const mockLayout: TopologyLayout = {
  id: 'default',
  name: 'Default',
  viewLevel: 'Detail',
  updatedAt: '2026-12-23T14:00:00Z',
  nodes: [
    { deviceId: 'room-1', x: 40, y: 40, kind: 'Group', label: 'SALA DE RACK-1', width: 520, height: 340 },
    { deviceId: 'mtx-1', x: 120, y: 120, kind: 'Device', label: 'MATRIZ 20x20', groupId: 'room-1' },
    {
      deviceId: 'sub-1',
      x: 560,
      y: 120,
      kind: 'Subsystem',
      label: 'CONTROL SONIDO',
      childTopologyId: 'control-sonido',
      boundaryPorts: [{ id: 'bp-1', label: 'DNT 1', direction: 'Input', signalType: 'AudioDante' }],
    },
  ],
  edges: [
    {
      id: 'e1',
      sourceDeviceId: 'mtx-1',
      targetDeviceId: 'sub-1',
      targetBoundaryPortId: 'bp-1',
      signalType: 'AudioDante',
      wireLabel: '01-DNT',
    },
  ],
};

vi.mock('../../services/apiClient', () => ({
  API_BASE: '',
  getAuthToken: vi.fn(() => null),
  apiClient: {
    getTopologies: vi.fn(),
    getTopologyById: vi.fn(),
    getTopologyHierarchy: vi.fn(),
    getTopologySignals: vi.fn(),
    getCatalog: vi.fn(),
    getDeviceConfigs: vi.fn(),
    probeTopologyPoint: vi.fn(),
    validateTopologyLink: vi.fn(),
    saveTopologyById: vi.fn(),
    deleteTopology: vi.fn(),
  },
}));

import { apiClient } from '../../services/apiClient';

beforeAll(() => {
  if (typeof globalThis.ResizeObserver === 'undefined') {
    globalThis.ResizeObserver = class ResizeObserver {
      observe() {}
      unobserve() {}
      disconnect() {}
    };
  }
  if (typeof window.DOMMatrixReadOnly === 'undefined') {
    (window as unknown as { DOMMatrixReadOnly: unknown }).DOMMatrixReadOnly = class DOMMatrixReadOnly {
      m22 = 1;
      constructor() {}
    };
  }
});

describe('TopologyView render stability', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    vi.mocked(apiClient.getTopologies).mockResolvedValue([
      { id: 'default', name: 'Default', nodeCount: 3, edgeCount: 1, updatedAt: '2026-12-23T14:00:00Z', viewLevel: 'Detail' },
    ]);
    vi.mocked(apiClient.getTopologyById).mockResolvedValue(mockLayout);
    vi.mocked(apiClient.getTopologyHierarchy).mockResolvedValue({
      topologyId: 'default',
      breadcrumbs: [{ id: 'default', name: 'Default', viewLevel: 'Detail' }],
      children: [],
      boundaryMismatches: [],
    });
    vi.mocked(apiClient.getTopologySignals).mockResolvedValue({});
    vi.mocked(apiClient.getCatalog).mockResolvedValue([]);
    vi.mocked(apiClient.getDeviceConfigs).mockResolvedValue([]);
    vi.mocked(apiClient.probeTopologyPoint).mockRejectedValue(new Error('not found'));
    vi.mocked(apiClient.validateTopologyLink).mockResolvedValue({ isCompatible: true, severity: 'Ok' });
  });

  it('mounts and loads nodes, room, subsystem, and edge without infinite render loop', async () => {
    const devices: DeviceSummary[] = [
      {
        id: 'mtx-1',
        name: 'MATRIZ 20x20',
        deviceType: 'VideoRouter',
        protocol: 'Videohub',
        endpoint: '127.0.10.1:9990',
        connectionState: 'Connected',
        capabilities: ['RouterControl'],
      },
    ];

    render(
      <TopologyView
        devices={devices}
        alarms={[]}
        portsByDevice={{
          'mtx-1': [
            { index: 0, label: 'SDI IN 1', direction: 'Input', level: 'Video', isLocked: false },
            { index: 0, label: 'SDI OUT 1', direction: 'Output', level: 'Video', isLocked: false },
          ],
        }}
        crosspointsByDevice={{}}
        talliesByDevice={{}}
        parametersByDevice={{}}
        routerConfigsByDevice={{}}
        authStatus={{ authEnabled: false, authenticated: true, role: 'Admin' }}
        topologyUpdateSeq={0}
        signalEssenceSeq={0}
        onInspectDevice={vi.fn()}
        onHydrateLiveState={vi.fn().mockResolvedValue(undefined)}
      />,
    );

    await waitFor(() => {
      expect(screen.getByText('Signal Flow Topology')).toBeInTheDocument();
      expect(screen.getByText('Librería')).toBeInTheDocument();
      expect(screen.getByText('SALA DE RACK-1')).toBeInTheDocument();
      expect(screen.getByText('CONTROL SONIDO')).toBeInTheDocument();
    });
  });

  it('auto-saves after edits and flushes dirty changes on unmount with keepalive', async () => {
    const fetchSpy = vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response('{}', { status: 200 }));
    vi.mocked(apiClient.saveTopologyById).mockResolvedValue(mockLayout);

    const { unmount } = render(
      <TopologyView
        devices={[]}
        alarms={[]}
        portsByDevice={{}}
        crosspointsByDevice={{}}
        talliesByDevice={{}}
        parametersByDevice={{}}
        routerConfigsByDevice={{}}
        authStatus={{ authEnabled: false, authenticated: true, role: 'Admin' }}
        topologyUpdateSeq={0}
        signalEssenceSeq={0}
        onInspectDevice={vi.fn()}
        onHydrateLiveState={vi.fn().mockResolvedValue(undefined)}
      />,
    );

    await waitFor(() => {
      expect(screen.getByText('SALA DE RACK-1')).toBeInTheDocument();
    });

    // Trigger a dirty state immediately via Level toggle.
    fireEvent.click(screen.getByRole('button', { name: 'Level: Detail' }));
    await waitFor(() => {
      expect(screen.getByRole('button', { name: 'Level: Macro' })).toBeInTheDocument();
    });

    // Unmount immediately (simulates switching menu/tab before 700ms debounce).
    unmount();

    expect(fetchSpy).toHaveBeenCalledWith(
      expect.stringContaining('/api/topologies/default'),
      expect.objectContaining({
        method: 'PUT',
        keepalive: true,
      }),
    );

    fetchSpy.mockRestore();
  });

  it('allows renaming active sheet and deleting non-default sheets from Hojas sidebar', async () => {
    vi.mocked(apiClient.getTopologies).mockResolvedValue([
      { id: 'default', name: 'Default', nodeCount: 3, edgeCount: 1, updatedAt: '2026-12-23T14:00:00Z', viewLevel: 'Detail' },
      { id: 'control-sonido', name: 'Control Sonido', nodeCount: 2, edgeCount: 0, updatedAt: '2026-12-23T14:00:00Z', viewLevel: 'Detail', parentTopologyId: 'default' },
    ]);
    vi.mocked(apiClient.saveTopologyById).mockResolvedValue({ ...mockLayout, name: 'Estudio Principal' });
    vi.mocked(apiClient.deleteTopology).mockResolvedValue();
    const confirmSpy = vi.spyOn(window, 'confirm').mockReturnValue(true);

    render(
      <TopologyView
        devices={[]}
        alarms={[]}
        portsByDevice={{}}
        crosspointsByDevice={{}}
        talliesByDevice={{}}
        parametersByDevice={{}}
        routerConfigsByDevice={{}}
        authStatus={{ authEnabled: false, authenticated: true, role: 'Admin' }}
        topologyUpdateSeq={0}
        signalEssenceSeq={0}
        onInspectDevice={vi.fn()}
        onHydrateLiveState={vi.fn().mockResolvedValue(undefined)}
      />,
    );

    await waitFor(() => {
      expect(screen.getByRole('button', { name: /Default/i })).toBeInTheDocument();
    });

    // Rename active sheet from header
    fireEvent.click(screen.getByTitle('Renombrar hoja actual (Default)'));
    const renameInput = screen.getByLabelText('Renombrar hoja actual');
    fireEvent.change(renameInput, { target: { value: 'Estudio Principal' } });
    fireEvent.submit(renameInput.closest('form')!);

    await waitFor(() => {
      expect(apiClient.saveTopologyById).toHaveBeenCalledWith(
        'default',
        expect.objectContaining({ name: 'Estudio Principal' }),
        expect.any(Object),
      );
    });

    // Open Hojas tab and delete non-default sheet
    fireEvent.click(screen.getByRole('button', { name: /Hojas \(2\)/i }));
    fireEvent.click(screen.getByLabelText('Eliminar hoja Control Sonido'));

    await waitFor(() => {
      expect(apiClient.deleteTopology).toHaveBeenCalledWith('control-sonido');
    });

    confirmSpy.mockRestore();
  });
});
