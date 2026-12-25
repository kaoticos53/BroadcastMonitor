import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { WorkspaceConfigsModal } from './WorkspaceConfigsModal';

vi.mock('../../services/apiClient', () => ({
  apiClient: {
    getWorkspaces: vi.fn(),
    saveWorkspace: vi.fn(),
    loadWorkspace: vi.fn(),
    deleteWorkspace: vi.fn(),
    exportCurrentWorkspace: vi.fn(),
    importWorkspace: vi.fn(),
    resetEmptyWorkspace: vi.fn(),
  },
}));

import { apiClient } from '../../services/apiClient';

describe('WorkspaceConfigsModal', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    vi.mocked(apiClient.getWorkspaces).mockResolvedValue([
      {
        id: 'estudio-1',
        name: 'Estudio 1 Noticias',
        description: 'Setup completo',
        deviceCount: 4,
        topologyCount: 3,
        salvoCount: 2,
        ruleCount: 1,
        updatedAt: '2026-12-23T15:00:00Z',
      },
    ]);
    vi.mocked(apiClient.saveWorkspace).mockResolvedValue({
      id: 'estudio-2',
      name: 'Estudio 2',
      deviceCount: 2,
      topologyCount: 1,
      salvoCount: 0,
      ruleCount: 0,
      updatedAt: '2026-12-23T15:05:00Z',
    });
    vi.mocked(apiClient.loadWorkspace).mockResolvedValue({
      presetId: 'estudio-1',
      name: 'Estudio 1 Noticias',
      devicesApplied: 4,
      topologiesApplied: 3,
      portLabelsApplied: 0,
      salvosApplied: 2,
      rulesApplied: 1,
      warnings: [],
      appliedAt: '2026-12-23T15:06:00Z',
    });
  });

  it('lists saved workspaces, saves a new one, and loads an existing one with confirmation', async () => {
    const onChanged = vi.fn().mockResolvedValue(undefined);
    render(
      <WorkspaceConfigsModal
        open
        authStatus={{ authEnabled: false, authenticated: true, role: 'Admin' }}
        onClose={vi.fn()}
        onWorkspaceChanged={onChanged}
      />,
    );

    await waitFor(() => {
      expect(screen.getByText('Estudio 1 Noticias')).toBeInTheDocument();
    });

    fireEvent.change(screen.getByPlaceholderText(/Nombre/i), {
      target: { value: 'Estudio 2' },
    });
    fireEvent.click(screen.getByRole('button', { name: 'Guardar actual' }));

    await waitFor(() => {
      expect(apiClient.saveWorkspace).toHaveBeenCalledWith({
        name: 'Estudio 2',
        description: null,
      });
    });

    fireEvent.click(screen.getByRole('button', { name: 'Cargar' }));
    fireEvent.click(screen.getByRole('button', { name: 'Sí, cargar' }));

    await waitFor(() => {
      expect(apiClient.loadWorkspace).toHaveBeenCalledWith('estudio-1');
      expect(onChanged).toHaveBeenCalledTimes(1);
    });
  });
});
