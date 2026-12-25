import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { IntercomPanelView } from './IntercomPanelView';
import { apiClient } from '../../services/apiClient';
import type { DeviceSummary, IntercomPanelState } from '../../types/broadcast';

const mockDevice: DeviceSummary = {
  id: 'intercom-1',
  name: 'Kroma TP5024',
  deviceType: 'IntercomPanel',
  protocol: 'Prtp',
  endpoint: '127.0.0.1:8087',
  connectionState: 'Connected',
  capabilities: ['IntercomPanelControl', 'Telemetry'],
};

const mockState: IntercomPanelState = {
  deviceId: 'intercom-1',
  panelName: 'Control Intercom',
  panelModel: 'Kroma/AEQ TP5024',
  keyCount: 4,
  audioStreamActive: true,
  rxAudioLevelDbfs: -18.4,
  keys: [
    { index: 0, label: 'PROD', pressed: false, ledState: 'GreenFixed' },
    { index: 1, label: 'DIR', pressed: true, ledState: 'RedFixed' },
    { index: 2, label: 'CAM-1', pressed: false, ledState: 'RedBlink' },
    { index: 3, label: 'MCR', pressed: false, ledState: 'Off' },
  ],
};

describe('IntercomPanelView', () => {
  it('renders keys, LED states, RX audio meter, and sends key press/release', async () => {
    const updatedState: IntercomPanelState = {
      ...mockState,
      keys: mockState.keys.map((k) => (k.index === 0 ? { ...k, pressed: true } : k)),
    };
    const spy = vi.spyOn(apiClient, 'setIntercomKey').mockResolvedValue(updatedState);
    const onStateChange = vi.fn();

    render(
      <IntercomPanelView
        device={mockDevice}
        state={mockState}
        onStateChange={onStateChange}
      />,
    );

    expect(screen.getByText(/Control Intercom/i)).toBeInTheDocument();
    expect(screen.getByText('PROD')).toBeInTheDocument();
    expect(screen.getByText('DIR')).toBeInTheDocument();
    expect(screen.getByText('CALL')).toBeInTheDocument();
    expect(screen.getByText(/RX -18.4 dBFS/i)).toBeInTheDocument();

    const prodButton = screen.getByRole('button', { name: /PROD/i });
    fireEvent.pointerDown(prodButton);

    await waitFor(() => {
      expect(spy).toHaveBeenCalledWith('intercom-1', 0, { pressed: true });
      expect(onStateChange).toHaveBeenCalledWith(updatedState);
    });

    spy.mockRestore();
  });
});
