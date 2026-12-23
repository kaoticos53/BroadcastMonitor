import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import type { Crosspoint, DeviceSummary, RouterPort } from '../types/broadcast';
import { RouterMatrixPanel } from './RouterMatrixPanel';

const DEVICE: DeviceSummary = {
  id: 'vh-1',
  name: 'Videohub 12x12',
  deviceType: 'VideoRouter',
  protocol: 'Videohub',
  endpoint: '127.0.0.1:9990',
  connectionState: 'Connected',
  capabilities: ['RouterControl', 'RouterLockControl', 'RouterConfigurationControl'],
};

const PORTS: RouterPort[] = [
  { index: 0, label: 'CAM 1', direction: 'Input', level: 'Video', isLocked: false },
  { index: 1, label: 'CAM 2', direction: 'Input', level: 'Video', isLocked: false },
  {
    index: 0,
    label: 'PGM',
    direction: 'Output',
    level: 'Video',
    isLocked: true,
    lockOwnership: 'Owned',
  },
  {
    index: 1,
    label: 'PVW',
    direction: 'Output',
    level: 'Video',
    isLocked: true,
    lockOwnership: 'LockedByOther',
  },
  {
    index: 2,
    label: 'AUX 1',
    direction: 'Output',
    level: 'Video',
    isLocked: false,
    lockOwnership: 'Unlocked',
  },
  { index: 0, label: 'MON 1', direction: 'Output', level: 'Monitoring', isLocked: false },
  { index: 0, label: 'SER IN 1', direction: 'Input', level: 'Serial', isLocked: false },
  { index: 0, label: 'SER OUT 1', direction: 'Output', level: 'Serial', isLocked: false },
];

const CROSSPOINTS: Crosspoint[] = [
  {
    deviceId: 'vh-1',
    destinationIndex: 0,
    sourceIndex: 0,
    level: 'Video',
    isLocked: true,
    lockOwnership: 'Owned',
    updatedAt: '2026-12-22T00:00:00Z',
  },
  {
    deviceId: 'vh-1',
    destinationIndex: 1,
    sourceIndex: 1,
    level: 'Video',
    isLocked: true,
    lockOwnership: 'LockedByOther',
    updatedAt: '2026-12-22T00:00:00Z',
  },
  {
    deviceId: 'vh-1',
    destinationIndex: 2,
    sourceIndex: 0,
    level: 'Video',
    isLocked: false,
    lockOwnership: 'Unlocked',
    updatedAt: '2026-12-22T00:00:00Z',
  },
];

describe('RouterMatrixPanel', () => {
  it('orders levels Video -> Monitoring -> Serial and falls back to Video inputs on Monitoring', async () => {
    const user = userEvent.setup();
    render(
      <RouterMatrixPanel
        device={DEVICE}
        ports={PORTS}
        crosspoints={CROSSPOINTS}
        error={null}
        isAdmin={false}
        onRoute={vi.fn().mockResolvedValue(undefined)}
        onToggleLock={vi.fn().mockResolvedValue(undefined)}
      />,
    );

    const levelTablist = screen.getByRole('tablist', { name: 'Router levels' });
    const tabs = within(levelTablist).getAllByRole('tab');
    expect(tabs.map((t) => t.textContent?.trim())).toEqual(['Video', 'Monitoring', 'Serial']);

    await user.click(within(levelTablist).getByRole('tab', { name: 'Monitoring' }));
    expect(screen.getByText('CAM 1')).toBeInTheDocument();
    expect(screen.getByText('MON 1')).toBeInTheDocument();
  });

  it('shows Force (F) only for Admin and routes unlocked crosspoints', async () => {
    const user = userEvent.setup();
    const onRoute = vi.fn().mockResolvedValue(undefined);
    const onForceUnlock = vi.fn().mockResolvedValue(undefined);

    const { rerender } = render(
      <RouterMatrixPanel
        device={DEVICE}
        ports={PORTS}
        crosspoints={CROSSPOINTS}
        error={null}
        isAdmin={false}
        onRoute={onRoute}
        onToggleLock={vi.fn().mockResolvedValue(undefined)}
        onForceUnlock={onForceUnlock}
      />,
    );

    expect(screen.queryByRole('button', { name: 'Force (F)' })).not.toBeInTheDocument();

    rerender(
      <RouterMatrixPanel
        device={DEVICE}
        ports={PORTS}
        crosspoints={CROSSPOINTS}
        error={null}
        isAdmin={true}
        onRoute={onRoute}
        onToggleLock={vi.fn().mockResolvedValue(undefined)}
        onForceUnlock={onForceUnlock}
      />,
    );

    // Click unlocked XY crosspoint to route.
    await user.click(screen.getByRole('button', { name: 'Route CAM 2 to AUX 1' }));
    expect(onRoute).toHaveBeenCalledWith(2, 1, 'Video');

    // Switch to Table tab to click Force (F) button on LockedByOther output.
    await user.click(screen.getByRole('tab', { name: 'Table' }));
    const forceBtn = screen.getByRole('button', { name: 'Force (F)' });
    await user.click(forceBtn);
    expect(onForceUnlock).toHaveBeenCalledWith(1, 'Video');

    // Verify Owned (O) and Locked (L) badges appear.
    expect(screen.getByText(/Owned \(O\)/i)).toBeInTheDocument();
    expect(screen.getByText(/Locked \(L\)/i)).toBeInTheDocument();
  });
});
