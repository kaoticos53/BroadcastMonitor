import { render, screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import type { CustomWidgetDefinition, CustomWidgetType } from '../../types/broadcast';
import { CustomWidgetRenderer } from './CustomWidgetRenderer';
import type { WidgetRuntimeContext } from './types';
import {
  WIDGET_CATEGORIES,
  WIDGET_LIST,
  WIDGET_REGISTRY,
  createWidgetFromPlugin,
  getWidgetsByCategory,
} from './widgetRegistry';

const ALL_WIDGET_TYPES: CustomWidgetType[] = [
  'KpiGauge',
  'TimeseriesChart',
  'DataTable',
  'AlarmLed',
  'ActionButton',
  'RouterMini',
  'GroupFrame',
  'SectionHeader',
  'ClockWidget',
  'NavLinkButton',
  'HealthHeartbeat',
  'SignalPathMini',
  'PowerSummary',
  'SwitchPortStrip',
  'DualAreaChart',
];

const sampleRuntime: WidgetRuntimeContext = {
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
      id: 'vh-1',
      name: 'SmartHub 20x20',
      deviceType: 'VideoRouter',
      protocol: 'BlackmagicVideohub',
      endpoint: '10.0.0.20:9990',
      connectionState: 'Connected',
      capabilities: ['RouterControl'],
    },
  ],
  parametersByDevice: {
    'ups-1': [
      {
        deviceId: 'ups-1',
        id: 'ups_temp',
        name: 'Temp',
        value: 25,
        unit: '°C',
        isValid: true,
        timestamp: '2026-12-25T00:00:00Z',
      },
    ],
  },
  alarms: [],
  portsByDevice: {},
  crosspointsByDevice: {},
  salvos: [],
  canOperate: true,
};

describe('widgetRegistry', () => {
  it('registers all 15 CustomWidgetType entries with unique types and valid categories', () => {
    const validCategories = new Set(WIDGET_CATEGORIES.map((c) => c.id));
    expect(WIDGET_LIST).toHaveLength(ALL_WIDGET_TYPES.length);

    const seen = new Set<string>();
    for (const type of ALL_WIDGET_TYPES) {
      const plugin = WIDGET_REGISTRY[type];
      expect(plugin).toBeDefined();
      expect(plugin.type).toBe(type);
      expect(validCategories.has(plugin.category)).toBe(true);
      expect(seen.has(plugin.type)).toBe(false);
      seen.add(plugin.type);
    }
  });

  it('groups all 15 widgets via getWidgetsByCategory without omitting any', () => {
    const groups = getWidgetsByCategory();
    const flattened = groups.flatMap((g) => g.widgets.map((w) => w.type));
    expect(flattened).toHaveLength(ALL_WIDGET_TYPES.length);
    expect(new Set(flattened)).toEqual(new Set(ALL_WIDGET_TYPES));
  });

  it('creates coherent defaults for each widget type including specialized bindings', () => {
    const routerWidget = createWidgetFromPlugin('RouterMini', {
      id: 'w-router',
      count: 0,
      runtime: sampleRuntime,
    });
    expect(routerWidget.colSpan).toBe(12);
    expect(routerWidget.rowSpan).toBe(2);
    expect(routerWidget.width).toBe(640);
    expect(routerWidget.height).toBe(384);
    expect(routerWidget.binding.deviceId).toBe('vh-1');

    const switchWidget = createWidgetFromPlugin('SwitchPortStrip', {
      id: 'w-sw',
      count: 1,
      runtime: sampleRuntime,
    });
    expect(switchWidget.width).toBe(480);
    expect(switchWidget.binding.portCount).toBe(16);
    expect(switchWidget.binding.portPrefix).toBe('if_oper_status');
    expect(switchWidget.binding.deviceId).toBe('ups-1');
    expect(switchWidget.binding.parameterId).toBe('ups_temp');

    const clock = createWidgetFromPlugin('ClockWidget', {
      id: 'w-clk',
      count: 2,
      runtime: sampleRuntime,
    });
    expect(clock.timezoneMode).toBe('Local');
    expect(clock.showSeconds).toBe(true);

    const section = createWidgetFromPlugin('SectionHeader', {
      id: 'w-sec',
      count: 3,
      runtime: sampleRuntime,
    });
    expect(section.colSpan).toBe(12);
    expect(section.height).toBe(96);
    expect(section.textSize).toBe('lg');
    expect(section.textAlign).toBe('left');

    const nav = createWidgetFromPlugin('NavLinkButton', {
      id: 'w-nav',
      count: 4,
      runtime: sampleRuntime,
    });
    expect(nav.binding.navTargetView).toBe('topology');

    const path = createWidgetFromPlugin('SignalPathMini', {
      id: 'w-path',
      count: 5,
      runtime: sampleRuntime,
    });
    expect(path.binding.portDirection).toBe('Output');
    expect(path.binding.portIndex).toBe(0);
  });

  it('renders fallback text for an unknown widget type', () => {
    const unknownWidget = {
      id: 'w-unknown',
      type: 'UnknownType' as CustomWidgetType,
      title: 'Unknown',
      binding: {},
      colSpan: 4,
      rowSpan: 1,
      x: 0,
      y: 0,
      width: 300,
      height: 180,
    } satisfies CustomWidgetDefinition;

    render(<CustomWidgetRenderer widget={unknownWidget} ctx={sampleRuntime} />);
    expect(screen.getByText('Widget no soportado')).toBeInTheDocument();
  });
});
