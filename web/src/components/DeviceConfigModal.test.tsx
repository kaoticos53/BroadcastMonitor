import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { apiClient } from '../services/apiClient';
import type { DeviceConfiguration } from '../types/broadcast';
import { DeviceConfigModal } from './DeviceConfigModal';

describe('DeviceConfigModal — SimulatedSignalSource', () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it('creates and edits a SimulatedSignalSource with Output Signal Name and Video Format', async () => {
    const user = userEvent.setup();
    const existing: DeviceConfiguration = {
      id: 'cam-1',
      name: 'Cámara 1',
      driverType: 'SimulatedSignalSource',
      host: 'simulated',
      port: 0,
      enabled: true,
      settingsJson: JSON.stringify({
        signalName: 'CAM ESTUDIO 1',
        videoFormat: '1080p50',
        mediaLabel: '3G-SDI',
        portCount: '1',
      }),
      blueprintId: 'virtual-signal-source',
    };

    vi.spyOn(apiClient, 'getDeviceConfigs').mockResolvedValue([existing]);
    vi.spyOn(apiClient, 'getSupportedDrivers').mockResolvedValue([
      'Videohub',
      'SimulatedSignalSource',
    ]);
    vi.spyOn(apiClient, 'getProfiles').mockResolvedValue([]);
    vi.spyOn(apiClient, 'getCatalog').mockResolvedValue([
      {
        id: 'virtual-signal-source',
        name: 'Simulated Signal Source (1x SDI Out)',
        role: 'Ingest',
        driverType: 'SimulatedSignalSource',
        controlTransport: 'Virtual',
        defaultPort: 0,
        defaultSettingsJson: JSON.stringify({
          signalName: 'CAM 1',
          videoFormat: '1080p50',
          mediaLabel: '3G-SDI',
          portCount: '1',
        }),
        controlProtocol: 'Virtual Signal Essence Source',
        description: 'Simulated source',
        configurationGuide: '',
        ports: [
          {
            index: 0,
            label: 'SDI OUT 1',
            direction: 'Output',
            mediaType: 'Sdi3G',
            protocolName: '3G-SDI',
          },
        ],
        operations: [],
      },
    ]);

    const updateSpy = vi.spyOn(apiClient, 'updateDeviceConfig').mockResolvedValue(existing);
    const onChanged = vi.fn().mockResolvedValue(undefined);

    render(<DeviceConfigModal open onClose={vi.fn()} onChanged={onChanged} />);

    // Existing source displays its configured signal name badge in the list.
    expect(await screen.findByText('Signal: CAM ESTUDIO 1')).toBeInTheDocument();

    // Edit the source and change Output Signal Name + Video Format.
    await user.click(screen.getByRole('button', { name: 'Edit' }));
    const signalInput = screen.getByLabelText('Output Signal Name');
    expect(signalInput).toHaveValue('CAM ESTUDIO 1');

    await user.clear(signalInput);
    await user.type(signalInput, 'BARRAS EBU');
    await user.selectOptions(screen.getByLabelText('Video Format'), '2160p50');
    await user.click(screen.getByRole('button', { name: /Update|Save/i }));

    expect(updateSpy).toHaveBeenCalledTimes(1);
    const [updatedId, payload] = updateSpy.mock.calls[0];
    expect(updatedId).toBe('cam-1');
    const parsedSettings = JSON.parse(payload.settingsJson || '{}') as Record<string, string>;
    expect(parsedSettings.signalName).toBe('BARRAS EBU');
    expect(parsedSettings.videoFormat).toBe('2160p50');
    expect(onChanged).toHaveBeenCalledTimes(1);
  });
});
