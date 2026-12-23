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

  it('supports Real/Simulated dual mode fields and quick mode switching for protocol devices', async () => {
    const user = userEvent.setup();
    const existingSim: DeviceConfiguration = {
      id: 'vh-mcr-1',
      name: 'MCR Videohub',
      driverType: 'Videohub',
      host: '10.20.1.50',
      port: 9990,
      enabled: true,
      mode: 'Simulated',
      simulatedHost: '127.0.10.1',
      simulatedPort: 9990,
    };

    vi.spyOn(apiClient, 'getDeviceConfigs').mockResolvedValue([existingSim]);
    vi.spyOn(apiClient, 'getSupportedDrivers').mockResolvedValue(['Videohub']);
    vi.spyOn(apiClient, 'getProfiles').mockResolvedValue([]);
    vi.spyOn(apiClient, 'getCatalog').mockResolvedValue([]);
    const createSpy = vi.spyOn(apiClient, 'createDeviceConfig').mockResolvedValue(existingSim);
    const switchSpy = vi.spyOn(apiClient, 'switchDeviceMode').mockResolvedValue({ ...existingSim, mode: 'Real' });
    const onChanged = vi.fn().mockResolvedValue(undefined);

    render(<DeviceConfigModal open onClose={vi.fn()} onChanged={onChanged} />);

    // Existing row shows simulated badge and quick Switch to Real button.
    expect(await screen.findByText('Sim: 127.0.10.1:9990')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Switch to Real' }));
    expect(switchSpy).toHaveBeenCalledWith('vh-mcr-1', 'Real');

    // Fill a new Videohub in Simulated mode while preserving Real Host/Port.
    await user.type(screen.getByLabelText('ID'), 'vh-mcr-2');
    await user.type(screen.getByLabelText('Name'), 'MCR Videohub 2');
    await user.selectOptions(screen.getByLabelText('Operation Mode'), 'Simulated');

    const simHostInput = screen.getByLabelText('Simulated Bind IP');
    const simPortInput = screen.getByLabelText('Simulated Port');
    await user.type(screen.getByLabelText('Real Host'), '10.20.1.51');
    await user.clear(simHostInput);
    await user.type(simHostInput, '127.0.10.2');
    await user.clear(simPortInput);
    await user.type(simPortInput, '9990');

    await user.click(screen.getByRole('button', { name: 'Create Device' }));
    expect(createSpy).toHaveBeenCalledTimes(1);
    const payload = createSpy.mock.calls[0][0];
    expect(payload.mode).toBe('Simulated');
    expect(payload.host).toBe('10.20.1.51');
    expect(payload.port).toBe(9990);
    expect(payload.simulatedHost).toBe('127.0.10.2');
    expect(payload.simulatedPort).toBe(9990);
  });
});
