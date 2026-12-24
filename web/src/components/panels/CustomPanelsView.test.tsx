import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { CustomPanelsView } from './CustomPanelsView';
import { apiClient } from '../../services/apiClient';
import type { CustomPanelDefinition } from '../../types/broadcast';

const mockPanel: CustomPanelDefinition = {
  id: 'panel-ups-1',
  name: 'UPS Control',
  scope: 'Global',
  layoutMode: 'Grid',
  isTemplate: false,
  viewOrder: 0,
  widgets: [
    {
      id: 'w-1',
      type: 'KpiGauge',
      title: 'Battery Temp',
      binding: { deviceId: 'ups-1', parameterId: 'ups_battery_temp' },
      colSpan: 4,
      rowSpan: 1,
      x: 16,
      y: 16,
      width: 280,
      height: 180,
      warningThreshold: 40,
      criticalThreshold: 50,
      unit: '°C',
    },
  ],
};

describe('CustomPanelsView', () => {
  it('renders live widget values, supports switching Grid/Canvas layout, adding widgets and saving', async () => {
    const getSpy = vi.spyOn(apiClient, 'getCustomPanels').mockResolvedValue([mockPanel]);
    const catSpy = vi.spyOn(apiClient, 'getCatalog').mockResolvedValue([]);
    const saveSpy = vi.spyOn(apiClient, 'saveCustomPanel').mockResolvedValue(mockPanel);

    render(
      <CustomPanelsView
        authStatus={{ authEnabled: false, authenticated: true, role: 'Admin' }}
        runtime={{
          devices: [
            {
              id: 'ups-1',
              name: 'MCR UPS',
              deviceType: 'Ups',
              protocol: 'SNMP',
              endpoint: '127.0.0.1:161',
              connectionState: 'Connected',
              capabilities: ['Telemetry'],
            },
          ],
          parametersByDevice: {
            'ups-1': [
              {
                deviceId: 'ups-1',
                id: 'ups_battery_temp',
                name: 'Battery Temp',
                value: 42,
                unit: '°C',
                isValid: true,
                timestamp: '2026-12-24T00:00:00Z',
              },
            ],
          },
          alarms: [],
          portsByDevice: {},
          crosspointsByDevice: {},
          salvos: [],
          canOperate: true,
        }}
      />,
    );

    await waitFor(() => {
      expect(screen.getByText('UPS Control')).toBeInTheDocument();
      expect(screen.getByText('42')).toBeInTheDocument();
    });

    // Enter edit mode, switch to Canvas Libre, add AlarmLed widget, and save
    fireEvent.click(screen.getByRole('button', { name: 'Editar Panel' }));
    fireEvent.change(screen.getByLabelText('Modo de layout'), { target: { value: 'Canvas' } });
    fireEvent.click(screen.getByRole('button', { name: '+ Alarmas / LED' }));
    fireEvent.click(screen.getByRole('button', { name: 'Guardar' }));

    await waitFor(() => {
      expect(saveSpy).toHaveBeenCalledWith(
        'panel-ups-1',
        expect.objectContaining({
          layoutMode: 'Canvas',
          widgets: expect.arrayContaining([
            expect.objectContaining({ type: 'KpiGauge' }),
            expect.objectContaining({ type: 'AlarmLed' }),
          ]),
        }),
      );
    });

    getSpy.mockRestore();
    catSpy.mockRestore();
    saveSpy.mockRestore();
  });

  it('renders RouterMini using RouterMatrixPanel (XY Matrix / Table) and routes crosspoints', async () => {
    const routerPanel: CustomPanelDefinition = {
      id: 'panel-router-1',
      name: 'Matriz Studio',
      scope: 'Global',
      layoutMode: 'Grid',
      isTemplate: false,
      viewOrder: 0,
      widgets: [
        {
          id: 'w-router',
          type: 'RouterMini',
          title: 'Control Matriz',
          binding: { deviceId: 'vh-1' },
          colSpan: 12,
          rowSpan: 2,
          x: 16,
          y: 16,
          width: 640,
          height: 384,
        },
      ],
    };

    const getSpy = vi.spyOn(apiClient, 'getCustomPanels').mockResolvedValue([routerPanel]);
    const catSpy = vi.spyOn(apiClient, 'getCatalog').mockResolvedValue([]);
    const routeSpy = vi.spyOn(apiClient, 'routeCrosspoint').mockResolvedValue({
      deviceId: 'vh-1',
      destinationIndex: 0,
      sourceIndex: 1,
      level: 'Video',
      isLocked: false,
    });
    const xptSpy = vi.spyOn(apiClient, 'getCrosspoints').mockResolvedValue([
      {
        deviceId: 'vh-1',
        destinationIndex: 0,
        sourceIndex: 1,
        level: 'Video',
        isLocked: false,
      },
    ]);

    render(
      <CustomPanelsView
        authStatus={{ authEnabled: false, authenticated: true, role: 'Admin' }}
        runtime={{
          devices: [
            {
              id: 'vh-1',
              name: 'SmartHub 20x20',
              deviceType: 'VideoRouter',
              protocol: 'BlackmagicVideohub',
              endpoint: '127.0.0.1:9990',
              connectionState: 'Connected',
              capabilities: ['RouterControl', 'RouterLockControl'],
            },
          ],
          parametersByDevice: {},
          alarms: [],
          portsByDevice: {
            'vh-1': [
              { index: 0, label: 'CAM 1', direction: 'Input', level: 'Video', isLocked: false },
              { index: 1, label: 'CAM 2', direction: 'Input', level: 'Video', isLocked: false },
              { index: 0, label: 'PGM', direction: 'Output', level: 'Video', isLocked: false },
            ],
          },
          crosspointsByDevice: {
            'vh-1': [
              {
                deviceId: 'vh-1',
                destinationIndex: 0,
                sourceIndex: 0,
                level: 'Video',
                isLocked: false,
              },
            ],
          },
          salvos: [],
          canOperate: true,
        }}
      />,
    );

    await waitFor(() => {
      expect(screen.getByText('Router Matrix Control')).toBeInTheDocument();
      expect(screen.getByRole('tab', { name: 'XY Matrix' })).toBeInTheDocument();
      expect(screen.getByRole('tab', { name: 'Table' })).toBeInTheDocument();
    });

    fireEvent.click(screen.getByRole('button', { name: 'Route CAM 2 to PGM' }));

    await waitFor(() => {
      expect(routeSpy).toHaveBeenCalledWith('vh-1', 0, 1, 'Video');
      expect(xptSpy).toHaveBeenCalledWith('vh-1');
    });

    getSpy.mockRestore();
    catSpy.mockRestore();
    routeSpy.mockRestore();
    xptSpy.mockRestore();
  });

  it('renders custom DataTable with static text, device IP, parameters, conditional text and LEDs, and supports editing via modal', async () => {
    const tablePanel: CustomPanelDefinition = {
      id: 'panel-table-1',
      name: 'Resumen General',
      scope: 'Global',
      layoutMode: 'Grid',
      isTemplate: false,
      viewOrder: 0,
      widgets: [
        {
          id: 'w-table',
          type: 'DataTable',
          title: 'Estado Equipos',
          binding: { deviceId: 'ups-1' },
          colSpan: 6,
          rowSpan: 1,
          x: 16,
          y: 16,
          width: 480,
          height: 240,
          tableColumns: [
            { id: 'c1', header: 'Zona' },
            { id: 'c2', header: 'IP' },
            { id: 'c3', header: 'Temp' },
            { id: 'c4', header: 'LED' },
          ],
          tableRows: [
            {
              id: 'r1',
              cells: [
                { sourceType: 'StaticText', staticText: 'Rack Principal', displayMode: 'Value' },
                { sourceType: 'DeviceProperty', deviceId: 'ups-1', propertyKey: 'ip', displayMode: 'Value' },
                {
                  sourceType: 'DeviceParameter',
                  deviceId: 'ups-1',
                  parameterId: 'ups_temp',
                  displayMode: 'ConditionalText',
                  rules: [
                    { operator: 'GreaterOrEqual', value: '45', text: 'CALIENTE' },
                  ],
                },
                {
                  sourceType: 'DeviceProperty',
                  deviceId: 'ups-1',
                  propertyKey: 'connectionState',
                  displayMode: 'Led',
                  defaultLedTone: 'Critical',
                  rules: [
                    { operator: 'Equals', value: 'Connected', text: 'En línea', ledTone: 'Ok' },
                  ],
                },
              ],
            },
          ],
        },
      ],
    };

    const getSpy = vi.spyOn(apiClient, 'getCustomPanels').mockResolvedValue([tablePanel]);
    const catSpy = vi.spyOn(apiClient, 'getCatalog').mockResolvedValue([]);

    render(
      <CustomPanelsView
        authStatus={{ authEnabled: false, authenticated: true, role: 'Admin' }}
        runtime={{
          devices: [
            {
              id: 'ups-1',
              name: 'MCR UPS',
              deviceType: 'Ups',
              protocol: 'SNMP',
              endpoint: '10.20.30.40:161',
              connectionState: 'Connected',
              capabilities: ['Telemetry'],
            },
          ],
          parametersByDevice: {
            'ups-1': [
              {
                deviceId: 'ups-1',
                id: 'ups_temp',
                name: 'Temp',
                value: 48,
                unit: '°C',
                isValid: true,
                timestamp: '2026-12-24T00:00:00Z',
              },
            ],
          },
          alarms: [],
          portsByDevice: {},
          crosspointsByDevice: {},
          salvos: [],
          canOperate: true,
        }}
      />,
    );

    await waitFor(() => {
      expect(screen.getByText('Rack Principal')).toBeInTheDocument();
      expect(screen.getByText('10.20.30.40')).toBeInTheDocument();
      expect(screen.getByText('CALIENTE')).toBeInTheDocument();
      expect(screen.getByText('En línea')).toBeInTheDocument();
    });

    // Open editor modal via inspector and add a 5th column
    fireEvent.click(screen.getByRole('button', { name: 'Editar Panel' }));
    fireEvent.click(screen.getByText('Estado Equipos'));
    fireEvent.click(screen.getByRole('button', { name: /Configurar columnas y celdas/ }));
    expect(screen.getByRole('dialog')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: '+ Columna' }));
    fireEvent.click(screen.getByRole('button', { name: 'Aplicar tabla' }));

    await waitFor(() => {
      expect(screen.getByText('Columna 5')).toBeInTheDocument();
    });

    getSpy.mockRestore();
    catSpy.mockRestore();
  });

  it('in Operations (focusDeviceId) allows selecting and multi-pinning global and device panels', async () => {
    const devPanel: CustomPanelDefinition = {
      id: 'panel-dev-1',
      name: 'Panel UPS',
      scope: 'Device',
      deviceId: 'ups-1',
      layoutMode: 'Grid',
      isTemplate: false,
      viewOrder: 0,
      widgets: [
        {
          id: 'w-a',
          type: 'KpiGauge',
          title: 'Carga UPS',
          binding: { deviceId: 'ups-1', parameterId: 'ups_load' },
          colSpan: 4,
          rowSpan: 1,
          x: 16,
          y: 16,
          width: 280,
          height: 180,
        },
      ],
    };

    const globalPanel: CustomPanelDefinition = {
      id: 'panel-global-1',
      name: 'Vista General Sala',
      scope: 'Global',
      deviceId: null,
      layoutMode: 'Grid',
      isTemplate: false,
      viewOrder: 1,
      widgets: [
        {
          id: 'w-b',
          type: 'AlarmLed',
          title: 'Alarmas Globales',
          binding: { deviceId: null },
          colSpan: 4,
          rowSpan: 1,
          x: 16,
          y: 16,
          width: 280,
          height: 180,
        },
      ],
    };

    const getSpy = vi.spyOn(apiClient, 'getCustomPanels').mockResolvedValue([devPanel, globalPanel]);
    const catSpy = vi.spyOn(apiClient, 'getCatalog').mockResolvedValue([]);

    render(
      <CustomPanelsView
        authStatus={{ authEnabled: false, authenticated: true, role: 'Admin' }}
        focusDeviceId="ups-1"
        runtime={{
          devices: [
            {
              id: 'ups-1',
              name: 'MCR UPS',
              deviceType: 'Ups',
              protocol: 'SNMP',
              endpoint: '10.20.30.40:161',
              connectionState: 'Connected',
              capabilities: ['Telemetry'],
            },
          ],
          parametersByDevice: {
            'ups-1': [
              {
                deviceId: 'ups-1',
                id: 'ups_load',
                name: 'Load',
                value: 35,
                unit: '%',
                isValid: true,
                timestamp: '2026-12-24T00:00:00Z',
              },
            ],
          },
          alarms: [],
          portsByDevice: {},
          crosspointsByDevice: {},
          salvos: [],
          canOperate: true,
        }}
      />,
    );

    await waitFor(() => {
      expect(screen.getByText('Panel UPS')).toBeInTheDocument();
      expect(screen.getByText('Vista General Sala')).toBeInTheDocument();
      expect(screen.queryByText('Carga UPS')).not.toBeInTheDocument();
    });

    // Multi-pin both panels in Operations
    fireEvent.click(screen.getByLabelText('Mostrar Panel UPS en Operaciones'));
    fireEvent.click(screen.getByLabelText('Mostrar Vista General Sala en Operaciones'));

    await waitFor(() => {
      expect(screen.getByText('Carga UPS')).toBeInTheDocument();
      expect(screen.getByText('Alarmas Globales')).toBeInTheDocument();
    });

    // Uncheck all -> nothing shown
    fireEvent.click(screen.getByLabelText('Mostrar Panel UPS en Operaciones'));
    fireEvent.click(screen.getByLabelText('Mostrar Vista General Sala en Operaciones'));

    await waitFor(() => {
      expect(screen.queryByText('Carga UPS')).not.toBeInTheDocument();
      expect(screen.queryByText('Alarmas Globales')).not.toBeInTheDocument();
    });

    getSpy.mockRestore();
    catSpy.mockRestore();
  });

  it('supports Undo, Redo and Duplicate widget in edit mode', async () => {
    const getSpy = vi.spyOn(apiClient, 'getCustomPanels').mockResolvedValue([mockPanel]);
    const catSpy = vi.spyOn(apiClient, 'getCatalog').mockResolvedValue([]);

    render(
      <CustomPanelsView
        authStatus={{ authEnabled: false, authenticated: true, role: 'Admin' }}
        runtime={{
          devices: [],
          parametersByDevice: {},
          alarms: [],
          portsByDevice: {},
          crosspointsByDevice: {},
          salvos: [],
          canOperate: true,
        }}
      />,
    );

    await waitFor(() => {
      expect(screen.getByText('Battery Temp')).toBeInTheDocument();
    });

    fireEvent.click(screen.getByRole('button', { name: 'Editar Panel' }));
    fireEvent.click(screen.getByText('Battery Temp'));
    fireEvent.click(screen.getByRole('button', { name: '⧉ Duplicar' }));

    await waitFor(() => {
      expect(screen.getByText('Battery Temp (copia)')).toBeInTheDocument();
    });

    fireEvent.click(screen.getByRole('button', { name: '↶ Deshacer' }));
    await waitFor(() => {
      expect(screen.queryByText('Battery Temp (copia)')).not.toBeInTheDocument();
    });

    fireEvent.click(screen.getByRole('button', { name: '↷ Rehacer' }));
    await waitFor(() => {
      expect(screen.getByText('Battery Temp (copia)')).toBeInTheDocument();
    });

    getSpy.mockRestore();
    catSpy.mockRestore();
  });
});
