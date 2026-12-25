import { act, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { usePortTelemetryHover } from '../../hooks/usePortTelemetryHover';
import type { PortTechnicalSnapshot } from '../../types/broadcast';
import { PortSignalTooltip } from './PortSignalTooltip';

const SAMPLE_SNAPSHOT: PortTechnicalSnapshot = {
  topologyId: 'default',
  nodeId: 'vh-1',
  portIndex: 2,
  direction: 'out',
  level: 'Video',
  label: {
    deviceId: 'vh-1',
    direction: 'Output',
    level: 'Video',
    portIndex: 2,
    fixedLabel: 'PGM TX',
    nativeLabel: 'OUT 3',
    tracedSourceLabel: 'CAM UHD 1',
    tracedSourceDeviceId: 'probe-1',
    tracedSourcePortIndex: 0,
    mode: 'FollowUpstream',
    effectiveLabel: 'CAM UHD 1',
    isLostOrImpacted: false,
  },
  mediaType: 'OpticalSdi',
  hardwareStatus: 'Optical',
  essence: {
    sourceDeviceId: 'probe-1',
    sourcePortIndex: 0,
    signalName: 'CAM UHD 1',
    videoFormat: '2160p50',
    mediaLabel: '12G-SDI',
    presence: 'Present',
    audioChannels: 8,
    audioLevelDbfs: -18.2,
    syncLocked: true,
    tallyState: 'Red',
    updatedAt: '2026-12-23T00:00:00Z',
  },
  metrics: [
    {
      id: 'local_crc',
      name: 'Local CRC',
      category: 'Signal',
      valueText: '0',
      sourceDeviceId: 'vh-1',
      isInheritedFromUpstream: false,
      timestamp: '2026-12-23T00:00:00Z',
      isValid: true,
    },
    {
      id: 'optical_rx_power.1',
      name: 'Optical RX Power',
      category: 'Optical',
      valueText: '-4.2',
      unit: 'dBm',
      sourceDeviceId: 'probe-1',
      isInheritedFromUpstream: true,
      timestamp: '2026-12-23T00:00:00Z',
      isValid: true,
    },
  ],
  pathHops: [
    { deviceId: 'probe-1', outputPortIndex: 0, signalType: 'Sdi', level: 'Video' },
    { deviceId: 'vh-1', outputPortIndex: 2, signalType: 'Sdi', level: 'Video' },
  ],
  activeAlarms: [
    {
      id: 'a1',
      deviceId: 'probe-1',
      code: 'SFP_WARN',
      severity: 'Warning',
      state: 'Active',
      message: 'SFP temperature elevated',
      raisedAt: '2026-12-23T00:00:00Z',
    },
  ],
  isImpacted: false,
};

function Harness({
  fetcher,
  cacheVersion = 0,
  onPin,
}: {
  fetcher: (
    topologyId: string,
    query: { nodeId: string; portIndex: number; direction: 'in' | 'out'; level?: string },
    signal?: AbortSignal,
  ) => Promise<PortTechnicalSnapshot>;
  cacheVersion?: number;
  onPin?: (s: PortTechnicalSnapshot) => void;
}) {
  const hover = usePortTelemetryHover({
    topologyId: 'default',
    cacheVersion,
    fetcher,
  });

  return (
    <div>
      <button
        type="button"
        onMouseEnter={(e) =>
          hover.onPortHoverStart(
            { nodeId: 'vh-1', portIndex: 2, direction: 'out', level: 'Video' },
            { x: e.clientX, y: e.clientY },
          )
        }
        onMouseLeave={hover.onPortHoverEnd}
      >
        Hover Port
      </button>
      <PortSignalTooltip
        open={hover.open}
        loading={hover.loading}
        error={hover.error}
        anchor={hover.anchor}
        snapshot={hover.snapshot}
        onMouseEnter={hover.onTooltipMouseEnter}
        onMouseLeave={hover.onTooltipMouseLeave}
        onPinInInspector={onPin}
      />
    </div>
  );
}

describe('PortSignalTooltip + usePortTelemetryHover', () => {
  beforeEach(() => {
    vi.useFakeTimers();
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it('cancels hover before 250ms with zero fetches and renders inherited SNMP metrics after 250ms', async () => {
    const fetcher = vi.fn().mockResolvedValue(SAMPLE_SNAPSHOT);
    const onPin = vi.fn();

    render(<Harness fetcher={fetcher} onPin={onPin} />);
    const trigger = screen.getByRole('button', { name: 'Hover Port' });

    // Leave early at 100ms -> 0 fetches.
    fireEvent.mouseEnter(trigger, { clientX: 50, clientY: 60 });
    await act(async () => {
      vi.advanceTimersByTime(100);
    });
    fireEvent.mouseLeave(trigger);
    await act(async () => {
      vi.advanceTimersByTime(300);
    });
    expect(fetcher).not.toHaveBeenCalled();

    // Hover >= 250ms -> fetches and displays rich telemetry.
    fireEvent.mouseEnter(trigger, { clientX: 50, clientY: 60 });
    await act(async () => {
      vi.advanceTimersByTime(260);
    });
    await act(async () => {
      await Promise.resolve();
    });

    expect(fetcher).toHaveBeenCalledTimes(1);
    expect(screen.getByRole('tooltip')).toBeInTheDocument();
    expect(screen.getByText('CAM UHD 1')).toBeInTheDocument();
    expect(screen.getByText('Fixed: PGM TX')).toBeInTheDocument();
    expect(screen.getByText('OPT')).toBeInTheDocument();
    expect(screen.getByText('probe-1:1 → vh-1:3')).toBeInTheDocument();
    expect(screen.getByText('-4.2 dBm')).toBeInTheDocument();
    expect(screen.getByText('via probe-1')).toBeInTheDocument();
    expect(screen.getByText('SFP temperature elevated')).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'Pin in Inspector' }));
    expect(onPin).toHaveBeenCalledWith(SAMPLE_SNAPSHOT);

    // Escape closes tooltip immediately.
    fireEvent.keyDown(window, { key: 'Escape' });
    expect(screen.queryByRole('tooltip')).not.toBeInTheDocument();
  });

  it('reuses 2s TTL cache and invalidates when cacheVersion bumps', async () => {
    const fetcher = vi.fn().mockResolvedValue(SAMPLE_SNAPSHOT);
    const { rerender } = render(<Harness fetcher={fetcher} cacheVersion={0} />);
    const trigger = screen.getByRole('button', { name: 'Hover Port' });

    fireEvent.mouseEnter(trigger);
    await act(async () => {
      vi.advanceTimersByTime(260);
      await Promise.resolve();
    });
    expect(fetcher).toHaveBeenCalledTimes(1);

    fireEvent.mouseLeave(trigger);
    await act(async () => {
      vi.advanceTimersByTime(200);
    });

    // Second hover within 2s hits TTL cache.
    fireEvent.mouseEnter(trigger);
    await act(async () => {
      vi.advanceTimersByTime(260);
      await Promise.resolve();
    });
    expect(fetcher).toHaveBeenCalledTimes(1);

    // Bumping cacheVersion invalidates cache.
    fireEvent.mouseLeave(trigger);
    await act(async () => {
      vi.advanceTimersByTime(200);
    });
    rerender(<Harness fetcher={fetcher} cacheVersion={1} />);

    fireEvent.mouseEnter(trigger);
    await act(async () => {
      vi.advanceTimersByTime(260);
      await Promise.resolve();
    });
    expect(fetcher).toHaveBeenCalledTimes(2);
  });

  it('always renders DB9 pill for Rs422 serial port snapshots', () => {
    render(
      <PortSignalTooltip
        open
        loading={false}
        error={null}
        anchor={{ x: 20, y: 20 }}
        snapshot={{
          ...SAMPLE_SNAPSHOT,
          level: 'Serial',
          mediaType: 'Rs422',
          hardwareStatus: 'Bnc',
          essence: null,
        }}
      />,
    );

    expect(screen.getByText('DB9')).toBeInTheDocument();
    expect(screen.queryByText('BNC')).not.toBeInTheDocument();
  });
});
