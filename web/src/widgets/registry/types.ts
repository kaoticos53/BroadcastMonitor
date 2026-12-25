import type { ComponentType } from 'react';
import type {
  Alarm,
  Crosspoint,
  CustomPanelDefinition,
  CustomWidgetDefinition,
  CustomWidgetType,
  DeviceSummary,
  Parameter,
  RouterPort,
  RoutingSalvo,
  TopologyEdge,
} from '../../types/broadcast';

export type WidgetCategory =
  | 'telemetry'
  | 'control'
  | 'status'
  | 'infrastructure'
  | 'layout';

export interface WidgetCategoryMeta {
  id: WidgetCategory;
  label: string;
}

export interface WidgetRuntimeContext {
  devices: DeviceSummary[];
  parametersByDevice: Record<string, Parameter[]>;
  alarms: Alarm[];
  portsByDevice: Record<string, RouterPort[]>;
  crosspointsByDevice: Record<string, Crosspoint[]>;
  salvos: RoutingSalvo[];
  canOperate: boolean;
  topologyEdges?: TopologyEdge[];
  onNavigate?: (target: { view?: string; panelId?: string; deviceId?: string }) => void;
}

export interface WidgetRendererProps {
  widget: CustomWidgetDefinition;
  ctx: WidgetRuntimeContext;
}

export interface WidgetInspectorProps {
  widget: CustomWidgetDefinition;
  panels: CustomPanelDefinition[];
  runtime: WidgetRuntimeContext;
  onUpdateWidget: (widgetId: string, patch: Partial<CustomWidgetDefinition>) => void;
  onOpenTableEditor?: (widgetId: string) => void;
}

export interface WidgetCreateContext {
  id: string;
  count: number;
  preferredDeviceId?: string | null;
  runtime: WidgetRuntimeContext;
}

export interface WidgetPlugin {
  type: CustomWidgetType;
  label: string;
  defaultTitle: string;
  category: WidgetCategory;
  defaultGrid: { colSpan: number; rowSpan: number };
  defaultCanvas: { width: number; height: number };
  createDefaults?: (ctx: WidgetCreateContext) => Partial<CustomWidgetDefinition>;
  Renderer: ComponentType<WidgetRendererProps>;
  Inspector?: ComponentType<WidgetInspectorProps>;
}
