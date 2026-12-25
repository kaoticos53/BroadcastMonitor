import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { apiClient } from '../../services/apiClient';
import { PlantModeModal } from './PlantModeModal';

describe('PlantModeModal', () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it('loads dry-run preview first and only applies live switch on confirm', async () => {
    const user = userEvent.setup();
    const switchSpy = vi
      .spyOn(apiClient, 'switchPlantMode')
      .mockResolvedValueOnce({
        dryRun: true,
        targetMode: 'Simulated',
        items: [
          {
            deviceId: 'vh-1',
            name: 'MCR Videohub',
            driverType: 'Videohub',
            previousMode: 'Real',
            nextMode: 'Simulated',
            targetEndpoint: '127.0.10.1:9990',
            applied: false,
            skippedReason: null,
          },
          {
            deviceId: 'src-1',
            name: 'Signal Source 1',
            driverType: 'SimulatedSignalSource',
            previousMode: 'Real',
            nextMode: 'Real',
            targetEndpoint: null,
            applied: false,
            skippedReason: 'Driver does not support protocol simulation',
          },
        ],
      })
      .mockResolvedValueOnce({
        dryRun: false,
        targetMode: 'Simulated',
        items: [
          {
            deviceId: 'vh-1',
            name: 'MCR Videohub',
            driverType: 'Videohub',
            previousMode: 'Real',
            nextMode: 'Simulated',
            targetEndpoint: '127.0.10.1:9990',
            applied: true,
            skippedReason: null,
          },
        ],
      });

    const onApplied = vi.fn().mockResolvedValue(undefined);
    const onClose = vi.fn();

    render(
      <PlantModeModal
        open
        currentPlantMode="All Real"
        onClose={onClose}
        onApplied={onApplied}
      />,
    );

    expect(await screen.findByText('MCR Videohub')).toBeInTheDocument();
    expect(screen.getByText('127.0.10.1:9990')).toBeInTheDocument();
    expect(screen.getByText(/does not support protocol simulation/i)).toBeInTheDocument();

    expect(switchSpy).toHaveBeenCalledTimes(1);
    expect(switchSpy).toHaveBeenCalledWith({
      targetMode: 'Simulated',
      dryRun: true,
    });
    expect(onApplied).not.toHaveBeenCalled();

    await user.click(screen.getByRole('button', { name: /Confirm & Apply/i }));

    await waitFor(() => {
      expect(switchSpy).toHaveBeenCalledTimes(2);
    });
    expect(switchSpy).toHaveBeenLastCalledWith({
      targetMode: 'Simulated',
      dryRun: false,
    });
    expect(onApplied).toHaveBeenCalledTimes(1);
  });
});
