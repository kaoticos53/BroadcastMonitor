import type {
  CustomTableCellDefinition,
  CustomTableConditionRule,
  TableConditionOperator,
  TableLedTone,
} from '../../../types/broadcast';
import type { WidgetRuntimeContext } from '../../registry/types';

function matchesTableCondition(
  rawValue: unknown,
  operator: TableConditionOperator,
  compareValue: string,
): boolean {
  const rawStr = rawValue === null || rawValue === undefined ? '' : String(rawValue);
  const cmpStr = compareValue ?? '';
  const numA = rawStr.trim() === '' ? Number.NaN : Number(rawStr);
  const numB = cmpStr.trim() === '' ? Number.NaN : Number(cmpStr);
  const bothNumeric = Number.isFinite(numA) && Number.isFinite(numB);

  switch (operator) {
    case 'Equals':
      return bothNumeric
        ? numA === numB
        : rawStr.trim().toLowerCase() === cmpStr.trim().toLowerCase();
    case 'NotEquals':
      return bothNumeric
        ? numA !== numB
        : rawStr.trim().toLowerCase() !== cmpStr.trim().toLowerCase();
    case 'GreaterThan':
      return bothNumeric && numA > numB;
    case 'GreaterOrEqual':
      return bothNumeric && numA >= numB;
    case 'LessThan':
      return bothNumeric && numA < numB;
    case 'LessOrEqual':
      return bothNumeric && numA <= numB;
    case 'Contains':
      return rawStr.toLowerCase().includes(cmpStr.trim().toLowerCase());
    default:
      return false;
  }
}

export interface EvaluatedTableCell {
  text: string;
  ledTone: TableLedTone | null;
  color?: string | null;
}

export function evaluateTableCell(
  cell: CustomTableCellDefinition,
  ctx: WidgetRuntimeContext,
  fallbackDeviceId?: string | null,
): EvaluatedTableCell {
  const devId = cell.deviceId || fallbackDeviceId || '';
  let rawValue: unknown = '';
  let autoUnit = '';

  if (cell.sourceType === 'StaticText') {
    rawValue = cell.staticText ?? '';
  } else if (cell.sourceType === 'DeviceParameter') {
    const param = (ctx.parametersByDevice[devId] ?? []).find((p) => p.id === cell.parameterId);
    rawValue = param?.value;
    autoUnit = param?.unit ?? '';
  } else if (cell.sourceType === 'DeviceProperty') {
    const dev = ctx.devices.find((d) => d.id === devId);
    switch (cell.propertyKey) {
      case 'name':
        rawValue = dev?.name ?? '—';
        break;
      case 'id':
        rawValue = dev?.id ?? '—';
        break;
      case 'endpoint':
        rawValue = dev?.endpoint ?? '—';
        break;
      case 'ip':
        rawValue = dev?.endpoint ? dev.endpoint.split(':')[0] : '—';
        break;
      case 'protocol':
        rawValue = dev?.protocol ?? '—';
        break;
      case 'deviceType':
        rawValue = dev?.deviceType ?? '—';
        break;
      case 'connectionState':
        rawValue = dev?.connectionState ?? '—';
        break;
      case 'alarmsCount':
        rawValue = ctx.alarms.filter(
          (a) => a.state === 'Active' && a.deviceId.toLowerCase() === devId.toLowerCase(),
        ).length;
        break;
      default:
        rawValue = '—';
    }
  }

  const matchedRule: CustomTableConditionRule | undefined = (cell.rules ?? []).find((r) =>
    matchesTableCondition(rawValue, r.operator, r.value),
  );

  const unit = cell.unit ?? autoUnit;
  const formattedRaw =
    rawValue !== null && rawValue !== undefined && rawValue !== ''
      ? `${String(rawValue)}${unit && cell.sourceType === 'DeviceParameter' ? ` ${unit}` : ''}`
      : '—';

  if (cell.displayMode === 'Led') {
    return {
      text: matchedRule?.text ?? cell.defaultText ?? '',
      ledTone: matchedRule?.ledTone ?? cell.defaultLedTone ?? 'Off',
      color: matchedRule?.color,
    };
  }

  if (cell.displayMode === 'ConditionalText') {
    return {
      text: matchedRule?.text ?? cell.defaultText ?? formattedRaw,
      ledTone: null,
      color: matchedRule?.color,
    };
  }

  return {
    text: matchedRule?.text ?? formattedRaw,
    ledTone: null,
    color: matchedRule?.color,
  };
}
