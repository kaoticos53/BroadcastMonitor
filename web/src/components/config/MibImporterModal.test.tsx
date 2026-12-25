import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { MibImporterModal } from './MibImporterModal';
import { apiClient } from '../../services/apiClient';
import type { MibParseResult, SnmpProfile } from '../../types/broadcast';

const mockParsed: MibParseResult = {
  modules: ['SAMPLE-MIB'],
  warnings: [],
  nodes: [
    {
      name: 'psuStatus',
      oid: '1.3.6.1.4.1.99999.1.2.0',
      moduleName: 'SAMPLE-MIB',
      kind: 'Scalar',
      suggestedDataType: 'Enum',
      suggestedQueryMode: 'Get',
      unit: null,
      description: 'PSU status',
      enumMap: { '1': 'ok', '3': 'failed' },
    },
  ],
};

describe('MibImporterModal', () => {
  it('parses pasted MIB text, selects a variable, and saves SNMP profile', async () => {
    const libSpy = vi.spyOn(apiClient, 'getMibLibrary').mockResolvedValue([]);
    const parseSpy = vi.spyOn(apiClient, 'parseMibs').mockResolvedValue({
      ...mockParsed,
      missingModules: ['VENDOR-BASE-MIB'],
    });
    const savedProfile: SnmpProfile = {
      profileId: 'sample-mib',
      name: 'SAMPLE-MIB',
      deviceType: 'GenericSnmp',
      version: 'v2c',
      defaultPort: 161,
      pollIntervalSeconds: 10,
      metrics: [],
    };
    const saveSpy = vi.spyOn(apiClient, 'saveSnmpProfile').mockResolvedValue(savedProfile);
    const onProfileSaved = vi.fn().mockResolvedValue(undefined);

    render(
      <MibImporterModal
        open
        onClose={vi.fn()}
        onProfileSaved={onProfileSaved}
      />,
    );

    const textarea = screen.getByPlaceholderText(/O pega aquí el texto del fichero MIB/i);
    fireEvent.change(textarea, { target: { value: 'SAMPLE-MIB DEFINITIONS ::= BEGIN END' } });
    fireEvent.click(screen.getByRole('button', { name: 'Analizar texto MIB' }));

    await waitFor(() => {
      expect(parseSpy).toHaveBeenCalled();
      expect(screen.getByText('psuStatus')).toBeInTheDocument();
      expect(screen.getByText(/Módulos base faltantes \(IMPORTS\): VENDOR-BASE-MIB/i)).toBeInTheDocument();
    });

    fireEvent.click(screen.getByLabelText('Seleccionar psuStatus'));
    fireEvent.click(screen.getByRole('button', { name: /Guardar Perfil \(1 seleccionados\)/i }));

    await waitFor(() => {
      expect(saveSpy).toHaveBeenCalledWith(
        'sample-mib',
        expect.objectContaining({
          profileId: 'sample-mib',
          metrics: [
            expect.objectContaining({
              oid: '1.3.6.1.4.1.99999.1.2.0',
              dataType: 'Enum',
            }),
          ],
        }),
      );
      expect(onProfileSaved).toHaveBeenCalledWith('sample-mib.json');
    });

    libSpy.mockRestore();
    parseSpy.mockRestore();
    saveSpy.mockRestore();
  });
});
