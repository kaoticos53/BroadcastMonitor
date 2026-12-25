import type { CustomWidgetDefinition, CustomWidgetType } from '../../types/broadcast';
import { actionButtonWidget } from '../control/ActionButtonWidget';
import { routerMiniWidget } from '../control/RouterMiniWidget';
import { powerSummaryWidget } from '../infrastructure/PowerSummaryWidget';
import { switchPortStripWidget } from '../infrastructure/SwitchPortStripWidget';
import { clockWidget } from '../layout/ClockWidget';
import { groupFrameWidget } from '../layout/GroupFrameWidget';
import { navLinkButtonWidget } from '../layout/NavLinkButtonWidget';
import { sectionHeaderWidget } from '../layout/SectionHeaderWidget';
import { alarmLedWidget } from '../status/AlarmLedWidget';
import { healthHeartbeatWidget } from '../status/HealthHeartbeatWidget';
import { signalPathMiniWidget } from '../status/SignalPathMiniWidget';
import { dataTableWidget } from '../telemetry/data-table/DataTableWidget';
import { dualAreaChartWidget } from '../telemetry/DualAreaChartWidget';
import { kpiGaugeWidget } from '../telemetry/KpiGaugeWidget';
import { timeseriesChartWidget } from '../telemetry/TimeseriesChartWidget';
import type { WidgetCategoryMeta, WidgetCreateContext, WidgetPlugin } from './types';

export const WIDGET_CATEGORIES: readonly WidgetCategoryMeta[] = [
  { id: 'telemetry', label: 'Telemetría' },
  { id: 'control', label: 'Control' },
  { id: 'status', label: 'Estado' },
  { id: 'infrastructure', label: 'Infraestructura' },
  { id: 'layout', label: 'Maquetación' },
];

export const WIDGET_REGISTRY: Record<CustomWidgetType, WidgetPlugin> = {
  KpiGauge: kpiGaugeWidget,
  TimeseriesChart: timeseriesChartWidget,
  DualAreaChart: dualAreaChartWidget,
  DataTable: dataTableWidget,
  ActionButton: actionButtonWidget,
  RouterMini: routerMiniWidget,
  AlarmLed: alarmLedWidget,
  HealthHeartbeat: healthHeartbeatWidget,
  SignalPathMini: signalPathMiniWidget,
  PowerSummary: powerSummaryWidget,
  SwitchPortStrip: switchPortStripWidget,
  GroupFrame: groupFrameWidget,
  SectionHeader: sectionHeaderWidget,
  ClockWidget: clockWidget,
  NavLinkButton: navLinkButtonWidget,
};

export const WIDGET_LIST: WidgetPlugin[] = Object.values(WIDGET_REGISTRY);

export function getWidgetsByCategory(): {
  category: WidgetCategoryMeta;
  widgets: WidgetPlugin[];
}[] {
  return WIDGET_CATEGORIES.map((category) => ({
    category,
    widgets: WIDGET_LIST.filter((w) => w.category === category.id),
  })).filter((group) => group.widgets.length > 0);
}

export function createWidgetFromPlugin(
  type: CustomWidgetType,
  ctx: WidgetCreateContext,
): CustomWidgetDefinition {
  const plugin = WIDGET_REGISTRY[type];
  const fallbackDevice = ctx.preferredDeviceId || ctx.runtime.devices[0]?.id || '';
  const baseBinding = {
    deviceId: fallbackDevice || null,
    parameterId: ctx.runtime.parametersByDevice[fallbackDevice]?.[0]?.id ?? null,
  };
  const extra = plugin.createDefaults?.(ctx) ?? {};

  return {
    id: ctx.id,
    type,
    title: plugin.defaultTitle,
    colSpan: plugin.defaultGrid.colSpan,
    rowSpan: plugin.defaultGrid.rowSpan,
    x: 16 + (ctx.count % 3) * 320,
    y: 16 + Math.floor(ctx.count / 3) * 208,
    width: plugin.defaultCanvas.width,
    height: plugin.defaultCanvas.height,
    ...extra,
    binding: {
      ...baseBinding,
      ...(extra.binding ?? {}),
    },
  };
}
