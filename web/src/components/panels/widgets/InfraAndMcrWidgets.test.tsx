import { fireEvent, render, screen } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import type { CustomWidgetDefinition } from '../../../types/broadcast';
import { CustomWidgetRenderer, type WidgetRuntimeContext } from '../WidgetRegistry';

function makeWidget(
  type: CustomWidgetDefinition['type'],
  title: string,
  extra: Partial<CustomWidgetDefinition> = {},
): CustomWidgetDefinition {
  return {
    id: `w-${type}`,
    type,
    title,
    binding: {},
    colSpan: 4,
    rowSpan: 1,
    x: 0,
    y: 0,
    width: 300,
    height: 180,
    ...extra,
  };
}

describe('InfraAndMcrWidgets (Puntos 3 y 4)', () => {
  const baseCtx: WidgetRuntimeContext = {
    devices: [
      {
        id: 'ups-1',
        name: 'SAI Principal',
        deviceType: 'Ups',
        protocol: 'SNMP',
        endpoint: '10.0.0.10:161',
        connectionState: 'Connected',
        capabilities: ['Telemetry'],
      },
      {
        id: 'sw-1',
        name: 'Switch Dante',
        deviceType: 'NetworkSwitch',
        protocol: 'SNMP',
        endpoint: '10.0.0.20:161',
        connectionState: 'Connected',
        capabilities: ['Telemetry'],
      },
      {
        id: 'cam-1',
        name: 'CAM 1',
        deviceType: 'SimulatedSignalSource',
        protocol: 'SimulatedSignalSource',
        endpoint: 'sim://cam-1',
        connectionState: 'Connected',
        capabilities: [],
      },
      {
        id: 'vh-1',
        name: 'SmartHub 20x20',
        deviceType: 'VideoRouter',
        protocol: 'BlackmagicVideohub',
        endpoint: '10.0.0.30:9990',
        connectionState: 'Connected',
        capabilities: ['RouterControl'],
      },
    ],
    parametersByDevice: {
      'ups-1': [
        {
          deviceId: 'ups-1',
          id: 'ups_output_source',
          name: 'Output Source',
          value: 'normal',
          isValid: true,
          timestamp: new Date().toISOString(),
        },
        {
          deviceId: 'ups-1',
          id: 'ups_charge_remaining',
          name: 'Charge',
          value: 92,
          unit: '%',
          isValid: true,
          timestamp: new Date().toISOString(),
        },
      ],
      'sw-1': [
        {
          deviceId: 'sw-1',
          id: 'if_oper_status_1',
          name: 'Port 1',
          value: 'up',
          portIndex: 0,
          isValid: true,
          timestamp: new Date().toISOString(),
        },
        {
          deviceId: 'sw-1',
          id: 'if_oper_status_2',
          name: 'Port 2',
          value: 'down',
          portIndex: 1,
          isValid: true,
          timestamp: new Date().toISOString(),
        },
        {
          deviceId: 'sw-1',
          id: 'rx_mbps',
          name: 'RX',
          value: 450,
          unit: 'Mbps',
          isValid: true,
          timestamp: new Date().toISOString(),
        },
        {
          deviceId: 'sw-1',
          id: 'tx_mbps',
          name: 'TX',
          value: 210,
          unit: 'Mbps',
          isValid: true,
          timestamp: new Date().toISOString(),
        },
      ],
    },
    alarms: [],
    portsByDevice: {
      'vh-1': [
        { index: 0, label: 'IN 1', direction: 'Input', level: 'Video', isLocked: false },
        { index: 0, label: 'OUT 1', direction: 'Output', level: 'Video', isLocked: false },
      ],
    },
    crosspointsByDevice: {
      'vh-1': [{ deviceId: 'vh-1', destinationIndex: 0, sourceIndex: 0, level: 'Video', isLocked: false }],
    },
    salvos: [],
    canOperate: true,
    topologyEdges: [
      {
        id: 'e1',
        sourceDeviceId: 'cam-1',
        sourcePortIndex: 0,
        targetDeviceId: 'vh-1',
        targetPortIndex: 0,
        signalType: 'Sdi',
      },
    ],
  };

  it('renders GroupFrame, SectionHeader, ClockWidget and NavLinkButton', () => {
    const navSpy = vi.fn();
    const ctx = { ...baseCtx, onNavigate: navSpy };

    render(
      <>
        <CustomWidgetRenderer widget={makeWidget('GroupFrame', 'RACK B1', { subtitle: 'Zona Matrices' })} ctx={ctx} />
        <CustomWidgetRenderer widget={makeWidget('SectionHeader', 'CONTROL CENTRAL', { textSize: 'lg' })} ctx={ctx} />
        <CustomWidgetRenderer widget={makeWidget('ClockWidget', 'Reloj UTC', { timezoneMode: 'Utc' })} ctx={ctx} />
        <CustomWidgetRenderer
          widget={makeWidget('NavLinkButton', 'Abrir Signal Flow', {
            binding: { navTargetView: 'topology' },
          })}
          ctx={ctx}
        />
      </>,
    );

    expect(screen.getByText('RACK B1')).toBeInTheDocument();
    expect(screen.getByText('Zona Matrices')).toBeInTheDocument();
    expect(screen.getByText('CONTROL CENTRAL')).toBeInTheDocument();
    expect(screen.getByText('UTC / ZULU')).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: /Abrir Signal Flow/ }));
    expect(navSpy).toHaveBeenCalledWith({ view: 'topology', panelId: undefined, deviceId: undefined });
  });

  it('renders HealthHeartbeat and SignalPathMini', () => {
    render(
      <>
        <CustomWidgetRenderer
          widget={makeWidget('HealthHeartbeat', 'Salud SAI', { binding: { deviceId: 'ups-1' } })}
          ctx={baseCtx}
        />
        <CustomWidgetRenderer
          widget={makeWidget('SignalPathMini', 'Ruta OUT 1', {
            binding: { deviceId: 'vh-1', portDirection: 'Output', portIndex: 0 },
          })}
          ctx={baseCtx}
        />
      </>,
    );

    expect(screen.getByText('SAI Principal')).toBeInTheDocument();
    expect(screen.getByText('10.0.0.10:161')).toBeInTheDocument();
    expect(screen.getByText('CAM 1')).toBeInTheDocument();
    expect(screen.getByText('SmartHub 20x20')).toBeInTheDocument();
  });

  it('renders PowerSummary, SwitchPortStrip and DualAreaChart', () => {
    render(
      <>
        <CustomWidgetRenderer
          widget={makeWidget('PowerSummary', 'Resumen SAI', { binding: { deviceId: 'ups-1' } })}
          ctx={baseCtx}
        />
        <CustomWidgetRenderer
          widget={makeWidget('SwitchPortStrip', 'Puertos', {
            binding: { deviceId: 'sw-1', portPrefix: 'if_oper_status', portCount: 4, criticalPorts: [2] },
          })}
          ctx={baseCtx}
        />
        <CustomWidgetRenderer
          widget={makeWidget('DualAreaChart', 'Tráfico', {
            binding: {
              deviceId: 'sw-1',
              parameterId: 'rx_mbps',
              secondaryDeviceId: 'sw-1',
              secondaryParameterId: 'tx_mbps',
            },
          })}
          ctx={baseCtx}
        />
      </>,
    );

    expect(screen.getByText('normal')).toBeInTheDocument();
    expect(screen.getByText('92%')).toBeInTheDocument();
    expect(screen.getByTitle(/Puerto 1: Port 1 = up/)).toHaveClass('is-up');
    expect(screen.getByTitle(/Puerto 2: Port 2 = down/)).toHaveClass('is-critical');
    expect(screen.getByText(/RX: 450 Mbps/)).toBeInTheDocument();
    expect(screen.getByText(/TX: 210 Mbps/)).toBeInTheDocument();
  });
});
