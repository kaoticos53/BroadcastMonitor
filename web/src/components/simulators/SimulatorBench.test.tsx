import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import type { SimulatorDaemonInstance, SimulatorWireLogEntry } from '../../types/broadcast';
import { HyperDeckFrontPanel } from './HyperDeckFrontPanel';
import { ProtocolWireLogPanel } from './ProtocolWireLogPanel';
import { SimulatorFaultBar } from './SimulatorFaultBar';
import { SnmpAgentFrontPanel } from './SnmpAgentFrontPanel';
import { TslUmdFrontPanel } from './TslUmdFrontPanel';
import { VideohubFrontPanel } from './VideohubFrontPanel';

describe('TWIN-4 Simulator Bench front-panels, fault bar, and wire log', () => {
  it('TslUmdFrontPanel renders displays, tally LEDs, brightness and gates actions by canOperate', async () => {
    const user = userEvent.setup();
    const onAction = vi.fn().mockResolvedValue(undefined);
    const state = {
      protocol: 'TslUmd',
      version: '5.0',
      transport: 'udp',
      brightness: 3,
      displays: [
        { screen: 0, index: 1, text: 'CAM 1 LIVE', leftTally: 'Red', rightTally: 'Green', textTally: 'Amber' },
      ],
      clients: [],
    };

    const { rerender } = render(<TslUmdFrontPanel state={state} canOperate={false} onAction={onAction} />);
    expect(screen.getByText('CAM 1 LIVE')).toBeInTheDocument();
    expect(screen.getByTitle('Left tally: Red')).toHaveClass('tally-led-red');
    expect(screen.getByTitle('Right tally: Green')).toHaveClass('tally-led-green');
    expect(screen.getByText('BRT 3/3')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Send Test UMD' })).toBeDisabled();

    rerender(<TslUmdFrontPanel state={state} canOperate onAction={onAction} />);
    await user.click(screen.getByRole('button', { name: 'Send Test UMD' }));
    expect(onAction).toHaveBeenCalledWith(
      expect.objectContaining({ action: 'send_test_umd' }),
    );
  });

  it('VideohubFrontPanel renders chassis state, locks, clients and triggers local actions', async () => {
    const user = userEvent.setup();
    const onAction = vi.fn().mockResolvedValue(undefined);
    const state = {
      protocol: 'Videohub',
      modelName: 'Smart Videohub 12x12',
      videoInputs: 4,
      videoOutputs: 4,
      takeMode: false,
      routing: { '0': 2, '1': 0 },
      lockedOutputs: [1],
      inputStatuses: { '0': 'BNC', '1': 'None' },
      clients: [{ id: 'abc12345', remote: '127.0.0.1:54321' }],
    };

    const { rerender } = render(<VideohubFrontPanel state={state} canOperate={false} onAction={onAction} />);
    expect(screen.getByText('Smart Videohub 12x12')).toBeInTheDocument();
    expect(screen.getByText('127.0.0.1:54321')).toBeInTheDocument();
    expect(screen.getByText('LOCKED')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Local Take' })).toBeDisabled();

    rerender(<VideohubFrontPanel state={state} canOperate onAction={onAction} />);
    await user.click(screen.getByRole('button', { name: 'Local Take' }));
    expect(onAction).toHaveBeenCalledWith(expect.objectContaining({ action: 'front_panel_take' }));

    await user.click(screen.getByRole('button', { name: 'Toggle SDI LOS' }));
    expect(onAction).toHaveBeenCalledWith(expect.objectContaining({ action: 'toggle_sdi_loss' }));

    await user.click(screen.getByRole('button', { name: 'Lock as Other' }));
    expect(onAction).toHaveBeenCalledWith(expect.objectContaining({ action: 'external_lock', locked: true }));
  });

  it('HyperDeckFrontPanel renders OLED timecode, slots and invokes transport/slot actions', async () => {
    const user = userEvent.setup();
    const onAction = vi.fn().mockResolvedValue(undefined);
    const state = {
      protocol: 'HyperDeck',
      modelName: 'HyperDeck Studio HD Pro',
      videoFormat: '1080p50',
      status: 'Stopped',
      speed: 0,
      timecode: '01:02:03:04',
      activeSlotId: 1,
      slots: [
        { slotId: 1, status: 'mounted', volumeName: 'SSD_A', recordingTimeSeconds: 3600 },
        { slotId: 2, status: 'empty', volumeName: 'SSD_B', recordingTimeSeconds: 0 },
      ],
    };

    render(<HyperDeckFrontPanel state={state} canOperate onAction={onAction} />);
    expect(screen.getByText('01:02:03:04')).toBeInTheDocument();
    expect(screen.getByText('SSD_A')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Play' }));
    expect(onAction).toHaveBeenCalledWith({ action: 'play' });

    await user.click(screen.getAllByRole('button', { name: 'Eject' })[0]);
    expect(onAction).toHaveBeenCalledWith({ action: 'toggle_slot_media', slotId: 1 });

    await user.click(screen.getAllByRole('button', { name: 'Disk Full' })[0]);
    expect(onAction).toHaveBeenCalledWith({ action: 'set_disk_full', slotId: 1, remainingSeconds: 0 });
  });

  it('SnmpAgentFrontPanel renders metrics and traps and invokes set_metric / send_trap', async () => {
    const user = userEvent.setup();
    const onAction = vi.fn().mockResolvedValue(undefined);
    const state = {
      protocol: 'Snmp',
      profileId: 'ups-rfc1628',
      community: 'public',
      trapTargetHost: '127.0.0.1',
      trapTargetPort: 162,
      requestCount: 7,
      metrics: [
        { id: 'ups_charge_remaining', name: 'Estimated Charge Remaining', oid: 'ups.charge', index: 0, dataType: 'Integer', unit: '%', value: 95 },
      ],
      traps: [
        { trapOid: 'ups.trap.battery', alarmCode: 'UPS_TRAP_ON_BATTERY', severity: 'Warning', messageTemplate: 'On battery' },
      ],
    };

    render(<SnmpAgentFrontPanel state={state} canOperate onAction={onAction} />);
    expect(screen.getByText('ups-rfc1628')).toBeInTheDocument();

    const valueInput = screen.getByLabelText('Value for ups_charge_remaining');
    await user.clear(valueInput);
    await user.type(valueInput, '22');
    await user.click(screen.getByRole('button', { name: 'Set' }));
    expect(onAction).toHaveBeenCalledWith({ action: 'set_metric', metricId: 'ups_charge_remaining', index: 0, value: '22' });

    await user.click(screen.getByRole('button', { name: 'Fire Trap' }));
    expect(onAction).toHaveBeenCalledWith({ action: 'send_trap', trapId: 'UPS_TRAP_ON_BATTERY' });
  });

  it('SimulatorFaultBar triggers fault commands and enforces canOperate', async () => {
    const user = userEvent.setup();
    const onApplyFault = vi.fn().mockResolvedValue(undefined);
    const instance: SimulatorDaemonInstance = {
      id: 'vh-1',
      protocol: 'Videohub',
      bindAddress: '127.0.10.1',
      port: 9990,
      isListening: true,
      connectedClientCount: 1,
      extraLatencyMs: 0,
      forceNak: false,
      timeoutNoAck: false,
      packetLossPercent: 0,
      summary: 'ok',
    };

    const { rerender } = render(<SimulatorFaultBar instance={instance} canOperate={false} onApplyFault={onApplyFault} />);
    expect(screen.getByRole('button', { name: 'Drop Socket' })).toBeDisabled();

    rerender(<SimulatorFaultBar instance={instance} canOperate onApplyFault={onApplyFault} />);
    await user.click(screen.getByRole('button', { name: 'Drop Socket' }));
    expect(onApplyFault).toHaveBeenCalledWith({ faultType: 'drop_connection' });

    await user.click(screen.getByRole('button', { name: 'Force NAK' }));
    expect(onApplyFault).toHaveBeenCalledWith({ faultType: 'force_nak', enabled: true });

    await user.click(screen.getByRole('button', { name: 'Timeout (No ACK)' }));
    expect(onApplyFault).toHaveBeenCalledWith({ faultType: 'timeout_no_ack', enabled: true });

    await user.click(screen.getByRole('button', { name: 'Clear All' }));
    expect(onApplyFault).toHaveBeenCalledWith({ faultType: 'clear' });
  });

  it('ProtocolWireLogPanel filters by direction, pauses, and clears when allowed', async () => {
    const user = userEvent.setup();
    const onClear = vi.fn().mockResolvedValue(undefined);
    const onTogglePause = vi.fn();
    const entries: SimulatorWireLogEntry[] = [
      { seq: 1, timestamp: '2026-12-23T12:00:00Z', direction: 'RX', remote: '127.0.0.1:5000', summary: 'PING' },
      { seq: 2, timestamp: '2026-12-23T12:00:01Z', direction: 'FAULT', remote: 'control', summary: 'Forced NAK enabled' },
    ];

    const { rerender } = render(
      <ProtocolWireLogPanel
        entries={entries}
        paused={false}
        canOperate={false}
        onTogglePause={onTogglePause}
        onClear={onClear}
      />,
    );
    expect(screen.getByText('PING')).toBeInTheDocument();
    expect(screen.getByText('Forced NAK enabled')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Clear' })).toBeDisabled();

    await user.click(screen.getByRole('button', { name: 'FAULT' }));
    expect(screen.queryByText('PING')).not.toBeInTheDocument();
    expect(screen.getByText('Forced NAK enabled')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Pause' }));
    expect(onTogglePause).toHaveBeenCalledTimes(1);

    rerender(
      <ProtocolWireLogPanel
        entries={entries}
        paused={false}
        canOperate
        onTogglePause={onTogglePause}
        onClear={onClear}
      />,
    );
    await user.click(screen.getByRole('button', { name: 'Clear' }));
    expect(onClear).toHaveBeenCalledTimes(1);
  });
});
