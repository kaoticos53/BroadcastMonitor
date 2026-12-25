import type { AlarmSeverity, RouterPortDirection } from './core';

export type PortMediaType =
  | 'Generic'
  | 'Sdi3G'
  | 'Sdi12G'
  | 'FiberSt2110'
  | 'AesAudio'
  | 'Madi'
  | 'Dante'
  | 'TslUmd'
  | 'Gpi'
  | 'Genlock'
  | 'Ptp'
  | 'EthernetControl'
  | 'Rs232'
  | 'Rs422'
  | 'AcPower'
  | 'Sdi6G'
  | 'OpticalSdi'
  | 'UsbVideo';

export type DeviceRole =
  | 'Ingest'
  | 'Production'
  | 'Mcr'
  | 'Playout'
  | 'Distribution'
  | 'Infrastructure';

export type ControlTransportKind =
  | 'Tcp'
  | 'Udp'
  | 'Serial'
  | 'HttpRest'
  | 'WebSocket'
  | 'Snmp'
  | 'Virtual';

export interface PortBlueprint {
  index: number;
  label: string;
  direction: RouterPortDirection;
  mediaType: PortMediaType;
  protocolName?: string | null;
  description?: string | null;
  acceptedMediaTypes?: PortMediaType[] | null;
  allowedProtocols?: string[] | null;
}

export interface OperationDescriptor {
  name: string;
  description: string;
  capability?: string | null;
}

export interface BlueprintSimulatorDefaults {
  supportsSimulation: boolean;
  defaultSimulatedPort: number;
  defaultSimulatorSettingsJson?: string | null;
}

export interface DeviceBlueprint {
  id: string;
  name: string;
  role: DeviceRole;
  driverType: string;
  controlTransport: ControlTransportKind;
  defaultPort: number;
  controlProtocol: string;
  description: string;
  configurationGuide?: string | null;
  snmpProfilePath?: string | null;
  defaultSettingsJson?: string | null;
  ports?: PortBlueprint[] | null;
  operations?: OperationDescriptor[] | null;
  simulatorDefaults?: BlueprintSimulatorDefaults | null;
}

export interface PortCompatibilityResult {
  isCompatible: boolean;
  severity: 'Ok' | 'Info' | 'Warning' | 'Error';
  warningMessage?: string | null;
  suggestion?: string | null;
}

export interface ValidateTopologyLinkRequest {
  sourceBlueprintId?: string | null;
  sourcePortIndex?: number | null;
  sourceMediaType?: PortMediaType | null;
  targetBlueprintId?: string | null;
  targetPortIndex?: number | null;
  targetMediaType?: PortMediaType | null;
}

export interface SnmpProfileSummary {
  fileName: string;
  profileId: string;
  name: string;
  deviceType: string;
  version: string;
  pollIntervalSeconds: number;
}

export type MibObjectKind = 'Node' | 'Scalar' | 'Table' | 'Row' | 'Column' | 'Notification';
export type SnmpDataType = 'String' | 'Integer' | 'Double' | 'Boolean' | 'TimeTicks' | 'Enum';
export type SnmpQueryMode = 'Get' | 'Walk';
export type SnmpAlarmCondition =
  | 'Equals'
  | 'NotEquals'
  | 'GreaterThan'
  | 'LessThan'
  | 'GreaterThanOrEqual'
  | 'LessThanOrEqual';

export interface MibParsedNode {
  name: string;
  oid: string;
  moduleName: string;
  kind: MibObjectKind;
  suggestedDataType: SnmpDataType;
  suggestedQueryMode: SnmpQueryMode;
  syntax?: string | null;
  unit?: string | null;
  description?: string | null;
  enumMap?: Record<string, string> | null;
}

export interface MibParseResult {
  modules: string[];
  nodes: MibParsedNode[];
  warnings: string[];
  missingModules?: string[];
}

export interface MibLibraryEntry {
  fileName: string;
  moduleName: string;
  sizeBytes: number;
  updatedAt: string;
}

export interface SnmpAlarmRule {
  condition: SnmpAlarmCondition;
  threshold: string;
  severity: AlarmSeverity;
  message: string;
  code?: string | null;
}

export interface SnmpMetricDefinition {
  id: string;
  name: string;
  oid: string;
  mode: SnmpQueryMode;
  dataType: SnmpDataType;
  scale?: number;
  offset?: number;
  unit?: string | null;
  enumMap?: Record<string, string> | null;
  alarmRule?: SnmpAlarmRule | null;
  portIndex?: number | null;
  portDirection?: RouterPortDirection | null;
}

export interface SnmpTrapDefinition {
  trapOid: string;
  name: string;
  severity: AlarmSeverity;
  message: string;
  code?: string | null;
}

export interface SnmpProfile {
  profileId: string;
  name: string;
  deviceType: string;
  vendor?: string | null;
  version: string;
  defaultPort: number;
  pollIntervalSeconds: number;
  metrics: SnmpMetricDefinition[];
  traps?: SnmpTrapDefinition[];
}
