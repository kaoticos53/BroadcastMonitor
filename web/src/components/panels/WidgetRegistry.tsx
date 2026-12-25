import { useEffect, useMemo, useState } from 'react';
import {
  CartesianGrid,
  Line,
  LineChart,
  ResponsiveContainer,
  Tooltip,
  XAxis,
  YAxis,
} from 'recharts';
import { apiClient } from '../../services/apiClient';
import { RouterMatrixPanel } from '../routing/RouterMatrixPanel';
import {
  ClockWidgetView,
  DualAreaChartWidget,
  GroupFrameWidget,
  HealthHeartbeatWidget,
  NavLinkButtonWidget,
  PowerSummaryWidget,
  SectionHeaderWidget,
  SignalPathMiniWidget,
  SwitchPortStripWidget,
} from './widgets/InfraAndMcrWidgets';
import type {
  Alarm,
  Crosspoint,
  CustomTableCellDefinition,
  CustomTableConditionRule,
  CustomWidgetDefinition,
  DeviceSummary,
  Parameter,
  RouterPort,
  RoutingSalvo,
  TableConditionOperator,
  TableLedTone,
  TopologyEdge,
} from '../../types/broadcast';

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

interface WidgetRendererProps {
  widget: CustomWidgetDefinition;
  ctx: WidgetRuntimeContext;
}

export function CustomWidgetRenderer({ widget, ctx }: WidgetRendererProps) {
  const deviceId = widget.binding.deviceId ?? '';
  const deviceParams = ctx.parametersByDevice[deviceId] ?? [];
  const targetParam = widget.binding.parameterId
    ? deviceParams.find((p) => p.id === widget.binding.parameterId)
    : undefined;

  switch (widget.type) {
    case 'KpiGauge':
      return <KpiGaugeWidget widget={widget} param={targetParam} />;
    case 'TimeseriesChart':
      return <TimeseriesChartWidget widget={widget} param={targetParam} />;
    case 'DataTable':
      return <DataTableWidget widget={widget} params={deviceParams} ctx={ctx} />;
    case 'AlarmLed':
      return <AlarmLedWidget widget={widget} alarms={ctx.alarms} />;
    case 'ActionButton':
      return <ActionButtonWidget widget={widget} canOperate={ctx.canOperate} />;
    case 'RouterMini':
      return (
        <RouterMiniWidget
          device={ctx.devices.find((d) => d.id === deviceId)}
          ports={ctx.portsByDevice[deviceId] ?? []}
          crosspoints={ctx.crosspointsByDevice[deviceId] ?? []}
          canOperate={ctx.canOperate}
        />
      );
    case 'GroupFrame':
      return <GroupFrameWidget widget={widget} />;
    case 'SectionHeader':
      return <SectionHeaderWidget widget={widget} />;
    case 'ClockWidget':
      return <ClockWidgetView widget={widget} />;
    case 'NavLinkButton':
      return <NavLinkButtonWidget widget={widget} onNavigate={ctx.onNavigate} />;
    case 'HealthHeartbeat':
      return <HealthHeartbeatWidget widget={widget} ctx={ctx} />;
    case 'SignalPathMini':
      return <SignalPathMiniWidget widget={widget} ctx={ctx} />;
    case 'PowerSummary':
      return <PowerSummaryWidget widget={widget} ctx={ctx} />;
    case 'SwitchPortStrip':
      return <SwitchPortStripWidget widget={widget} ctx={ctx} />;
    case 'DualAreaChart':
      return <DualAreaChartWidget widget={widget} ctx={ctx} />;
    default:
      return <div className="muted-xs">Widget no soportado</div>;
  }
}

function KpiGaugeWidget({
  widget,
  param,
}: {
  widget: CustomWidgetDefinition;
  param?: Parameter;
}) {
  const rawVal = param?.value;
  const numVal = typeof rawVal === 'number' ? rawVal : Number(rawVal);
  const isNumeric = rawVal !== null && rawVal !== undefined && !Number.isNaN(numVal);

  const min = widget.minValue ?? 0;
  const max = widget.maxValue ?? 100;
  const pct = isNumeric
    ? Math.max(0, Math.min(100, ((numVal - min) / Math.max(0.0001, max - min)) * 100))
    : 0;

  let tone = 'ok';
  if (isNumeric) {
    if (
      widget.criticalThreshold !== null &&
      widget.criticalThreshold !== undefined &&
      numVal >= widget.criticalThreshold
    ) {
      tone = 'critical';
    } else if (
      widget.warningThreshold !== null &&
      widget.warningThreshold !== undefined &&
      numVal >= widget.warningThreshold
    ) {
      tone = 'warning';
    }
  }

  const unit = widget.unit || param?.unit || '';

  return (
    <div className="cp-kpi-body">
      <div className={`cp-kpi-value mono cp-tone-${tone}`}>
        {rawVal !== undefined && rawVal !== null ? String(rawVal) : '—'}
        {unit ? <span className="cp-kpi-unit">{unit}</span> : null}
      </div>
      {isNumeric && (
        <div className="cp-gauge-track">
          <div
            className={`cp-gauge-fill cp-fill-${tone}`}
            style={{ width: `${pct}%`, backgroundColor: tone === 'ok' && widget.color ? widget.color : undefined }}
          />
        </div>
      )}
      <div className="cp-kpi-meta muted-xs mono">
        {widget.binding.deviceId || 'Sin equipo'} · {widget.binding.parameterId || 'Sin variable'}
      </div>
    </div>
  );
}

function TimeseriesChartWidget({
  widget,
  param,
}: {
  widget: CustomWidgetDefinition;
  param?: Parameter;
}) {
  const [history, setHistory] = useState<{ t: string; v: number }[]>([]);

  useEffect(() => {
    if (!param) return;
    const num = typeof param.value === 'number' ? param.value : Number(param.value);
    if (Number.isNaN(num)) return;
    const label = new Date(param.timestamp || Date.now()).toLocaleTimeString();
    setHistory((prev) => [...prev.slice(-29), { t: label, v: num }]);
  }, [param]);

  if (history.length === 0) {
    return (
      <div className="cp-empty-widget muted-xs">
        Esperando muestras numéricas ({widget.binding.deviceId || '—'} / {widget.binding.parameterId || '—'})…
      </div>
    );
  }

  return (
    <div style={{ width: '100%', height: '100%', minHeight: 110 }}>
      <ResponsiveContainer width="100%" height="100%">
        <LineChart data={history} margin={{ top: 6, right: 8, left: -18, bottom: 2 }}>
          <CartesianGrid strokeDasharray="3 3" stroke="#1e293b" />
          <XAxis dataKey="t" tick={{ fontSize: 10, fill: '#94a3b8' }} hide />
          <YAxis tick={{ fontSize: 10, fill: '#94a3b8' }} />
          <Tooltip
            contentStyle={{ background: '#0f172a', border: '1px solid #334155', fontSize: '0.75rem' }}
          />
          <Line
            type="monotone"
            dataKey="v"
            stroke={widget.color || '#38bdf8'}
            strokeWidth={2}
            dot={false}
            isAnimationActive={false}
          />
        </LineChart>
      </ResponsiveContainer>
    </div>
  );
}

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
    const param = (ctx.parametersByDevice[devId] ?? []).find(
      (p) => p.id === cell.parameterId,
    );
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

function DataTableWidget({
  widget,
  params,
  ctx,
}: {
  widget: CustomWidgetDefinition;
  params: Parameter[];
  ctx: WidgetRuntimeContext;
}) {
  const customCols = widget.tableColumns ?? [];
  const customRows = widget.tableRows ?? [];

  const prefix = (widget.binding.parameterPrefix ?? '').trim().toLowerCase();
  const autoRows = useMemo(() => {
    const filtered = prefix
      ? params.filter(
          (p) => p.id.toLowerCase().includes(prefix) || p.name.toLowerCase().includes(prefix),
        )
      : params;
    return filtered.slice(0, 20);
  }, [params, prefix]);

  if (customCols.length > 0) {
    return (
      <div className="cp-table-wrap">
        <table className="cp-mini-table">
          <thead>
            <tr>
              {customCols.map((col) => (
                <th key={col.id} style={col.width ? { width: col.width } : undefined}>
                  {col.header}
                </th>
              ))}
            </tr>
          </thead>
          <tbody>
            {customRows.length === 0 ? (
              <tr>
                <td colSpan={customCols.length} className="muted-xs">
                  Sin filas definidas.
                </td>
              </tr>
            ) : (
              customRows.map((row) => (
                <tr key={row.id}>
                  {customCols.map((col, idx) => {
                    const cell = row.cells[idx] ?? {
                      sourceType: 'StaticText',
                      staticText: '',
                      displayMode: 'Value',
                    };
                    const evaluated = evaluateTableCell(cell, ctx, widget.binding.deviceId);
                    return (
                      <td
                        key={col.id}
                        style={evaluated.color ? { color: evaluated.color } : undefined}
                      >
                        {evaluated.ledTone ? (
                          <span className="cp-table-led-cell">
                            <span className={`cp-led cp-led-${evaluated.ledTone.toLowerCase()}`} />
                            {evaluated.text ? <span>{evaluated.text}</span> : null}
                          </span>
                        ) : (
                          <span className={cell.sourceType !== 'StaticText' ? 'mono' : undefined}>
                            {evaluated.text}
                          </span>
                        )}
                      </td>
                    );
                  })}
                </tr>
              ))
            )}
          </tbody>
        </table>
      </div>
    );
  }

  if (autoRows.length === 0) {
    return <div className="cp-empty-widget muted-xs">Sin parámetros para mostrar.</div>;
  }

  return (
    <div className="cp-table-wrap">
      <table className="cp-mini-table">
        <thead>
          <tr>
            <th>Variable</th>
            <th>Valor</th>
          </tr>
        </thead>
        <tbody>
          {autoRows.map((p) => (
            <tr key={p.id}>
              <td title={p.id}>{p.name}</td>
              <td className="mono">
                {String(p.value ?? '—')}
                {p.unit ? ` ${p.unit}` : ''}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

function AlarmLedWidget({
  widget,
  alarms,
}: {
  widget: CustomWidgetDefinition;
  alarms: Alarm[];
}) {
  const deviceId = widget.binding.deviceId;
  const active = useMemo(
    () =>
      alarms.filter(
        (a) =>
          a.state === 'Active' &&
          (!deviceId || a.deviceId.toLowerCase() === deviceId.toLowerCase()),
      ),
    [alarms, deviceId],
  );

  const hasCritical = active.some((a) => a.severity === 'Critical');
  const hasWarning = active.some((a) => a.severity === 'Warning');
  const ledClass = hasCritical
    ? 'cp-led-critical'
    : hasWarning
      ? 'cp-led-warning'
      : 'cp-led-ok';

  return (
    <div className="cp-alarm-body">
      <div className="cp-alarm-status-row">
        <span className={`cp-led ${ledClass}`} />
        <strong>
          {active.length === 0
            ? 'OK · Sin alarmas activas'
            : `${active.length} alarma(s) activa(s)`}
        </strong>
      </div>
      {active.slice(0, 4).map((a) => (
        <div key={a.id} className="cp-alarm-item">
          <span className={`badge ${a.severity === 'Critical' ? 'badge-critical' : 'badge-warning'}`}>
            {a.code}
          </span>
          <span className="muted-xs">{a.message}</span>
        </div>
      ))}
    </div>
  );
}

function ActionButtonWidget({
  widget,
  canOperate,
}: {
  widget: CustomWidgetDefinition;
  canOperate: boolean;
}) {
  const [busy, setBusy] = useState(false);
  const [status, setStatus] = useState<string | null>(null);

  const handleClick = async () => {
    if (!canOperate || busy) return;
    setBusy(true);
    setStatus(null);
    try {
      const devId = widget.binding.deviceId;
      const action = widget.binding.actionName || 'PollNow';
      if (action === 'ExecuteSalvo' && widget.binding.salvoId) {
        await apiClient.executeSalvo(widget.binding.salvoId);
        setStatus('Salvo ejecutado');
      } else if (action === 'SetIntercomKey' && devId) {
        await apiClient.setIntercomKey(devId, widget.binding.keyIndex ?? 0, { pressed: true });
        setStatus('Tecla enviada');
      } else if (action === 'PollNow' && devId) {
        await apiClient.getParameters(devId, true);
        setStatus('Poll OK');
      } else if (devId) {
        let args: Record<string, unknown> | undefined;
        if (widget.commandArgumentsJson?.trim()) {
          args = JSON.parse(widget.commandArgumentsJson) as Record<string, unknown>;
        }
        await apiClient.executeCommand(devId, action, args);
        setStatus('Comando OK');
      }
    } catch (err) {
      setStatus(err instanceof Error ? err.message : String(err));
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="cp-action-body">
      <button
        type="button"
        className="btn btn-primary cp-action-btn"
        disabled={!canOperate || busy}
        style={widget.color ? { backgroundColor: widget.color, borderColor: widget.color } : undefined}
        onClick={() => void handleClick()}
      >
        {busy ? 'Ejecutando…' : widget.title}
      </button>
      {status && <span className="muted-xs mono">{status}</span>}
    </div>
  );
}

function RouterMiniWidget({
  device,
  ports,
  crosspoints,
  canOperate,
}: {
  device?: DeviceSummary;
  ports: RouterPort[];
  crosspoints: Crosspoint[];
  canOperate: boolean;
}) {
  const [fetchedPorts, setFetchedPorts] = useState<RouterPort[] | null>(null);
  const [fetchedCrosspoints, setFetchedCrosspoints] = useState<Crosspoint[] | null>(null);
  const [error, setError] = useState<string | null>(null);

  const deviceId = device?.id;

  useEffect(() => {
    setFetchedPorts(null);
    setFetchedCrosspoints(null);
    setError(null);
  }, [deviceId]);

  useEffect(() => {
    if (!deviceId) return;
    if (ports.length > 0 && crosspoints.length > 0) return;

    let cancelled = false;
    Promise.all([
      ports.length > 0 ? Promise.resolve(ports) : apiClient.getPorts(deviceId),
      crosspoints.length > 0 ? Promise.resolve(crosspoints) : apiClient.getCrosspoints(deviceId),
    ])
      .then(([nextPorts, nextCrosspoints]) => {
        if (cancelled) return;
        if (ports.length === 0) setFetchedPorts(nextPorts);
        if (crosspoints.length === 0) setFetchedCrosspoints(nextCrosspoints);
      })
      .catch((err) => {
        if (!cancelled) {
          setError(err instanceof Error ? err.message : String(err));
        }
      });

    return () => {
      cancelled = true;
    };
  }, [deviceId, ports, crosspoints]);

  if (!device) {
    return (
      <div className="cp-empty-widget muted-xs">
        Selecciona una matriz en el inspector del widget.
      </div>
    );
  }

  const effectivePorts = ports.length > 0 ? ports : (fetchedPorts ?? []);
  const effectiveCrosspoints =
    fetchedCrosspoints !== null
      ? fetchedCrosspoints
      : crosspoints;

  const refreshCrosspoints = async () => {
    const next = await apiClient.getCrosspoints(device.id);
    setFetchedCrosspoints(next);
  };

  const handleRoute = async (destinationIndex: number, sourceIndex: number, level: string) => {
    if (!canOperate) {
      throw new Error('Tu rol actual es de solo lectura.');
    }
    setError(null);
    await apiClient.routeCrosspoint(device.id, destinationIndex, sourceIndex, level);
    await refreshCrosspoints();
  };

  const handleToggleLock = async (
    destinationIndex: number,
    isLocked: boolean,
    level: string,
    forceUnlock = false,
  ) => {
    if (!canOperate) {
      throw new Error('Tu rol actual es de solo lectura.');
    }
    setError(null);
    await apiClient.setOutputLock(device.id, destinationIndex, isLocked, level, forceUnlock);
    await refreshCrosspoints();
  };

  return (
    <div className="cp-router-mini">
      <RouterMatrixPanel
        device={device}
        ports={effectivePorts}
        crosspoints={effectiveCrosspoints}
        error={error}
        isAdmin={canOperate}
        onRoute={handleRoute}
        onToggleLock={(dest, locked, level) => handleToggleLock(dest, locked, level, false)}
        onForceUnlock={(dest, level) => handleToggleLock(dest, false, level, true)}
      />
    </div>
  );
}
