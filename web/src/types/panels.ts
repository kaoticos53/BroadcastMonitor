export type PanelLayoutMode = 'Grid' | 'Canvas';
export type PanelScope = 'Device' | 'Global';
export type CustomWidgetType =
  | 'KpiGauge'
  | 'TimeseriesChart'
  | 'DataTable'
  | 'AlarmLed'
  | 'ActionButton'
  | 'RouterMini'
  | 'GroupFrame'
  | 'SectionHeader'
  | 'ClockWidget'
  | 'NavLinkButton'
  | 'HealthHeartbeat'
  | 'SignalPathMini'
  | 'PowerSummary'
  | 'SwitchPortStrip'
  | 'DualAreaChart';

export interface CustomWidgetBinding {
  deviceId?: string | null;
  parameterId?: string | null;
  parameterPrefix?: string | null;
  actionName?: string | null;
  salvoId?: string | null;
  keyIndex?: number | null;
  outputIndices?: number[] | null;
  inputIndices?: number[] | null;
  secondaryDeviceId?: string | null;
  secondaryParameterId?: string | null;
  portPrefix?: string | null;
  portCount?: number | null;
  criticalPorts?: number[] | null;
  portIndex?: number | null;
  portDirection?: string | null;
  navTargetView?: string | null;
  navTargetPanelId?: string | null;
  navTargetDeviceId?: string | null;
}

export type TableCellSourceType = 'StaticText' | 'DeviceParameter' | 'DeviceProperty';
export type TableCellDisplayMode = 'Value' | 'ConditionalText' | 'Led';
export type TableConditionOperator =
  | 'Equals'
  | 'NotEquals'
  | 'GreaterThan'
  | 'GreaterOrEqual'
  | 'LessThan'
  | 'LessOrEqual'
  | 'Contains';
export type TableLedTone = 'Off' | 'Ok' | 'Warning' | 'Critical';

export interface CustomTableConditionRule {
  operator: TableConditionOperator;
  value: string;
  text?: string | null;
  ledTone?: TableLedTone | null;
  color?: string | null;
}

export interface CustomTableCellDefinition {
  sourceType: TableCellSourceType;
  staticText?: string | null;
  deviceId?: string | null;
  parameterId?: string | null;
  propertyKey?: string | null;
  displayMode: TableCellDisplayMode;
  unit?: string | null;
  defaultLedTone?: TableLedTone | null;
  defaultText?: string | null;
  rules?: CustomTableConditionRule[] | null;
}

export interface CustomTableRowDefinition {
  id: string;
  cells: CustomTableCellDefinition[];
}

export interface CustomTableColumnDefinition {
  id: string;
  header: string;
  width?: string | null;
}

export interface CustomWidgetDefinition {
  id: string;
  type: CustomWidgetType;
  title: string;
  binding: CustomWidgetBinding;
  colSpan: number;
  rowSpan: number;
  x: number;
  y: number;
  width: number;
  height: number;
  minValue?: number | null;
  maxValue?: number | null;
  warningThreshold?: number | null;
  criticalThreshold?: number | null;
  unit?: string | null;
  color?: string | null;
  commandArgumentsJson?: string | null;
  tableColumns?: CustomTableColumnDefinition[] | null;
  tableRows?: CustomTableRowDefinition[] | null;
  timezoneMode?: string | null;
  showSeconds?: boolean | null;
  showDate?: boolean | null;
  textSize?: string | null;
  textAlign?: string | null;
  subtitle?: string | null;
}

export interface CustomPanelDefinition {
  id: string;
  name: string;
  scope: PanelScope;
  layoutMode: PanelLayoutMode;
  deviceId?: string | null;
  blueprintId?: string | null;
  isTemplate: boolean;
  viewOrder: number;
  description?: string | null;
  widgets: CustomWidgetDefinition[];
  updatedAt?: string | null;
}
