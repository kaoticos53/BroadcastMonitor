import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { CatalogEditorModal } from './CatalogEditorModal';
import { apiClient } from '../../services/apiClient';
import type { DeviceBlueprint } from '../../types/broadcast';

const mockCatalog: DeviceBlueprint[] = [
  {
    id: 'kroma-prtp-intercom',
    name: 'Kroma TP5024',
    role: 'Production',
    driverType: 'Prtp',
    controlTransport: 'Udp',
    defaultPort: 8087,
    controlProtocol: 'PRTP',
    description: 'Intercom panel',
    ports: [
      {
        index: 0,
        label: 'PRTP UDP 8087',
        direction: 'Input',
        mediaType: 'EthernetControl',
        protocolName: 'PRTP',
        acceptedMediaTypes: ['EthernetControl'],
        allowedProtocols: ['PRTP'],
      },
    ],
  },
];

describe('CatalogEditorModal', () => {
  it('edits acceptedMediaTypes and allowedProtocols and saves blueprint', async () => {
    const savedBp: DeviceBlueprint = {
      ...mockCatalog[0],
      ports: [
        {
          ...mockCatalog[0].ports![0],
          allowedProtocols: ['PRTP', 'Ember+'],
        },
      ],
    };
    const spy = vi.spyOn(apiClient, 'saveCatalogBlueprint').mockResolvedValue(savedBp);
    const onSaved = vi.fn().mockResolvedValue(undefined);

    render(
      <CatalogEditorModal
        open
        initialCatalog={mockCatalog}
        onClose={vi.fn()}
        onSaved={onSaved}
      />,
    );

    expect(screen.getByText('Editor de Plantillas de Equipos')).toBeInTheDocument();

    const protoInput = screen.getByPlaceholderText(/Ej\. Videohub/i);
    fireEvent.change(protoInput, { target: { value: 'PRTP, Ember+' } });

    fireEvent.click(screen.getByRole('button', { name: 'Guardar Plantilla' }));

    await waitFor(() => {
      expect(spy).toHaveBeenCalledWith(
        'kroma-prtp-intercom',
        expect.objectContaining({
          id: 'kroma-prtp-intercom',
          ports: [
            expect.objectContaining({
              allowedProtocols: ['PRTP', 'Ember+'],
            }),
          ],
        }),
      );
      expect(onSaved).toHaveBeenCalled();
    });

    spy.mockRestore();
  });
});
