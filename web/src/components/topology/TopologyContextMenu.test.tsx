import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import {
  TopologyContextMenu,
  getVisibleContextActions,
  type TopologyContextTarget,
} from './TopologyContextMenu';

const PORT_OTHER_LOCKED: TopologyContextTarget = {
  kind: 'port',
  deviceId: 'vh-1',
  deviceName: 'Videohub 1',
  portIndex: 2,
  portLabel: 'PGM',
  direction: 'Output',
  level: 'Video',
  isLocked: true,
  lockOwnership: 'LockedByOther',
  canConfigureLabels: true,
  canLockOutputs: true,
};

const PORT_UNLOCKED: TopologyContextTarget = {
  ...PORT_OTHER_LOCKED,
  isLocked: false,
  lockOwnership: 'Unlocked',
};

const VIDEOHUB_NODE: TopologyContextTarget = {
  kind: 'node',
  deviceId: 'vh-1',
  deviceName: 'Videohub 1',
  isVideohubConfigurable: true,
  takeMode: false,
};

describe('TopologyContextMenu', () => {
  it('filters actions strictly by RBAC role', () => {
    const viewerPort = getVisibleContextActions(PORT_UNLOCKED, 'Viewer').map((a) => a.id);
    expect(viewerPort).toEqual(['probe', 'trace']);

    const opPort = getVisibleContextActions(PORT_UNLOCKED, 'Operator').map((a) => a.id);
    expect(opPort).toEqual(['probe', 'trace', 'rename', 'lock']);

    const opLockedOther = getVisibleContextActions(PORT_OTHER_LOCKED, 'Operator').map((a) => a.id);
    expect(opLockedOther).not.toContain('force-unlock');

    const adminLockedOther = getVisibleContextActions(PORT_OTHER_LOCKED, 'Admin').map((a) => a.id);
    expect(adminLockedOther).toContain('force-unlock');

    expect(getVisibleContextActions(VIDEOHUB_NODE, 'Operator').map((a) => a.id)).not.toContain('toggle-take-mode');
    expect(getVisibleContextActions(VIDEOHUB_NODE, 'Admin').map((a) => a.id)).toContain('toggle-take-mode');
  });

  it('closes on Escape and submits inline rename label', async () => {
    const user = userEvent.setup();
    const onClose = vi.fn();
    const onRenameLabel = vi.fn().mockResolvedValue(undefined);

    render(
      <TopologyContextMenu
        x={100}
        y={100}
        target={PORT_UNLOCKED}
        role="Operator"
        onClose={onClose}
        onProbePort={vi.fn().mockResolvedValue(undefined)}
        onTracePort={vi.fn()}
        onRenameLabel={onRenameLabel}
        onToggleLock={vi.fn().mockResolvedValue(undefined)}
        onToggleTakeMode={vi.fn().mockResolvedValue(undefined)}
        onOpenInternalSetup={vi.fn()}
        onOpenOperations={vi.fn()}
      />,
    );

    await user.click(screen.getByRole('menuitem', { name: 'Rename Label…' }));
    const input = screen.getByLabelText('New port label');
    await user.clear(input);
    await user.type(input, 'MAIN PGM');
    await user.click(screen.getByRole('button', { name: 'Save' }));

    expect(onRenameLabel).toHaveBeenCalledWith(PORT_UNLOCKED, 'MAIN PGM');
    expect(onClose).toHaveBeenCalledTimes(1);

    await user.keyboard('{Escape}');
    expect(onClose).toHaveBeenCalledTimes(2);
  });

  it('submits FollowUpstream port label mode via onConfigurePortLabel', async () => {
    const user = userEvent.setup();
    const onConfigurePortLabel = vi.fn().mockResolvedValue(undefined);
    const onClose = vi.fn();

    render(
      <TopologyContextMenu
        x={120}
        y={120}
        target={PORT_UNLOCKED}
        role="Operator"
        onClose={onClose}
        onProbePort={vi.fn().mockResolvedValue(undefined)}
        onTracePort={vi.fn()}
        onRenameLabel={vi.fn().mockResolvedValue(undefined)}
        onConfigurePortLabel={onConfigurePortLabel}
        onToggleLock={vi.fn().mockResolvedValue(undefined)}
        onToggleTakeMode={vi.fn().mockResolvedValue(undefined)}
        onOpenInternalSetup={vi.fn()}
        onOpenOperations={vi.fn()}
      />,
    );

    await user.click(screen.getByRole('menuitem', { name: 'Rename Label…' }));
    await user.selectOptions(screen.getByLabelText('Port label mode'), 'FollowUpstream');
    await user.clear(screen.getByLabelText('New port label'));
    await user.click(screen.getByRole('button', { name: 'Save' }));

    expect(onConfigurePortLabel).toHaveBeenCalledWith(PORT_UNLOCKED, null, 'FollowUpstream');
    expect(onClose).toHaveBeenCalledTimes(1);
  });
});
