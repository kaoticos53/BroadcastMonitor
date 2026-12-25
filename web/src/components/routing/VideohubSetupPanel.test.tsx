import { fireEvent, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import type {
  AuthStatus,
  DeviceSummary,
  RouterConfigurationSnapshot,
  RouterPort,
} from '../../types/broadcast';
import { VideohubSetupPanel } from './VideohubSetupPanel';

const DEVICE: DeviceSummary = {
  id: 'vh-setup',
  name: 'Smart Videohub 12x12',
  deviceType: 'VideoRouter',
  protocol: 'Videohub',
  endpoint: '127.0.0.1:9990',
  connectionState: 'Connected',
  capabilities: ['RouterControl', 'RouterLockControl', 'RouterConfigurationControl'],
};

const CONFIG: RouterConfigurationSnapshot = {
  deviceId: 'vh-setup',
  modelName: 'Smart Videohub 12x12',
  protocolVersion: '2.8',
  takeMode: false,
  outputTakeModes: {},
  videoInputStatuses: { 0: 'Bnc' },
  videoOutputStatuses: { 0: 'Bnc', 1: 'Optical' },
  serialPortDirections: { 0: 'Auto' },
  videoOutputLocks: { 0: 'Owned', 1: 'LockedByOther' },
  monitoringOutputLocks: {},
  serialPortLocks: {},
  initialDumpCompleted: true,
  updatedAt: '2026-12-22T00:00:00Z',
};

const PORTS: RouterPort[] = [
  { index: 0, label: 'CAM 1', direction: 'Input', level: 'Video', isLocked: false },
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
];

const VIEWER_AUTH: AuthStatus = {
  authEnabled: true,
  authenticated: true,
  username: 'viewer',
  role: 'Viewer',
};

const ADMIN_AUTH: AuthStatus = {
  authEnabled: true,
  authenticated: true,
  username: 'admin',
  role: 'Admin',
};

function makeCsvFile(content: string): File {
  const file = new File([content], 'labels.csv', { type: 'text/csv' });
  if (typeof file.text !== 'function') {
    Object.defineProperty(file, 'text', { value: async () => content });
  }
  return file;
}

describe('VideohubSetupPanel', () => {
  it('renders all 5 setup tabs and enforces read-only controls for Viewer', async () => {
    const user = userEvent.setup();
    render(
      <VideohubSetupPanel
        device={DEVICE}
        config={CONFIG}
        ports={PORTS}
        authStatus={VIEWER_AUTH}
        onSetPortLabel={vi.fn().mockResolvedValue(undefined)}
        onSetTakeMode={vi.fn().mockResolvedValue(undefined)}
        onSetSerialDirection={vi.fn().mockResolvedValue(undefined)}
        onSetOutputLock={vi.fn().mockResolvedValue(undefined)}
        onRefreshConfig={vi.fn().mockResolvedValue(undefined)}
      />,
    );

    expect(screen.getByRole('tab', { name: 'Chassis & Status' })).toBeInTheDocument();
    expect(screen.getByRole('tab', { name: 'Labels (Live + CSV)' })).toBeInTheDocument();
    expect(screen.getByRole('tab', { name: 'Locks & Force' })).toBeInTheDocument();
    expect(screen.getByRole('tab', { name: 'Take Mode & RS-422' })).toBeInTheDocument();
    expect(screen.getByRole('tab', { name: 'Snapshots & Drift' })).toBeInTheDocument();

    expect(screen.getByRole('heading', { name: /RS-422 Serial Ports \(DB9\)/i })).toBeInTheDocument();
    expect(screen.getByText(/Serial 1: DB9 · Auto/i)).toBeInTheDocument();
    expect(screen.getByText(/Serial 1: DB9 · Auto/i).textContent).not.toMatch(/BNC/i);

    await user.click(screen.getByRole('tab', { name: 'Labels (Live + CSV)' }));
    expect(screen.getByRole('button', { name: 'Import CSV' })).toBeDisabled();

    await user.click(screen.getByRole('tab', { name: 'Locks & Force' }));
    expect(screen.queryByRole('button', { name: 'Force Unlock (F)' })).not.toBeInTheDocument();

    await user.click(screen.getByRole('tab', { name: 'Take Mode & RS-422' }));
    expect(screen.getByRole('button', { name: /Global Take Mode:/i })).toBeDisabled();
    expect(
      screen.getByRole('heading', { name: /RS-422 Serial Port Directions \(DB9 D-Sub\)/i }),
    ).toBeInTheDocument();
    const serialRow = screen.getByText('Serial 1').closest('.vh-serial-row');
    expect(serialRow).not.toBeNull();
    expect(serialRow?.textContent).toContain('DB9');
    expect(serialRow?.textContent).not.toMatch(/BNC/i);
  });

  it('allows Admin to force-unlock LockedByOther output and imports valid/invalid CSV', async () => {
    const user = userEvent.setup();
    const onSetOutputLock = vi.fn().mockResolvedValue(undefined);
    const onSetPortLabel = vi.fn().mockResolvedValue(undefined);

    const { container } = render(
      <VideohubSetupPanel
        device={DEVICE}
        config={CONFIG}
        ports={PORTS}
        authStatus={ADMIN_AUTH}
        onSetPortLabel={onSetPortLabel}
        onSetTakeMode={vi.fn().mockResolvedValue(undefined)}
        onSetSerialDirection={vi.fn().mockResolvedValue(undefined)}
        onSetOutputLock={onSetOutputLock}
        onRefreshConfig={vi.fn().mockResolvedValue(undefined)}
      />,
    );

    await user.click(screen.getByRole('tab', { name: 'Locks & Force' }));
    await user.click(screen.getByRole('button', { name: 'Force Unlock (F)' }));
    expect(onSetOutputLock).toHaveBeenCalledWith(1, false, 'Video', true);

    await user.click(screen.getByRole('tab', { name: 'Labels (Live + CSV)' }));
    const fileInput = container.querySelector('input[type="file"]') as HTMLInputElement;
    expect(fileInput).toBeTruthy();

    fireEvent.change(fileInput, {
      target: { files: [makeCsvFile('bad,row\nInput,Video,0,Studio Cam 1')] },
    });

    expect(await screen.findByText(/CSV import finished: 1 applied, 1 failed\./i)).toBeInTheDocument();
    expect(onSetPortLabel).toHaveBeenCalledWith({
      direction: 'Input',
      level: 'Video',
      index: 0,
      label: 'Studio Cam 1',
    });
  });
});
