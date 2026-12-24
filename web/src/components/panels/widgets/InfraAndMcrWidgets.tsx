import { useEffect, useMemo, useState } from 'react';
import {
  Area,
  AreaChart,
  CartesianGrid,
  ResponsiveContainer,
  Tooltip,
  XAxis,
  YAxis,
} from 'recharts';
import { apiClient } from '../../../services/apiClient';
import { traceSignalPath } from '../../../utils/signalPath';
import type {
  Alarm,
  Crosspoint,
  CustomWidgetDefinition,
  DeviceSummary,
  Parameter,
  RouterPort,
  TopologyEdge,
} from '../../../types/broadcast';

export interface InfraWidgetContext {
  devices: DeviceSummary[];
  parametersByDevice: Record<string, Parameter[]>;
  alarms: Alarm[];
  portsByDevice: Record<string, RouterPort[]>;
  crosspointsByDevice: Record<string, Crosspoint[]>;
  topologyEdges?: TopologyEdge[];
  onNavigate?: (target: { view?: string; panelId?: string; deviceId?: string }) => void;
}

export function GroupFrameWidget({ widget }: { widget: CustomWidgetDefinition }) {
  return (
    <div
      className="cp-group-frame-inner"
      style={widget.color ? { borderColor: widget.color } : undefined}
    >
      <div
        className="cp-group-frame-label"
        style={widget.color ? { color: widget.color } : undefined}
      >
        {widget.title}
      </div>
      {widget.subtitle && <div className="muted-xs">{widget.subtitle}</div>}
    </div>
  );
}

export function SectionHeaderWidget({ widget }: { widget: CustomWidgetDefinition }) {
  const sizeClass = `cp-sec-size-${widget.textSize || 'md'}`;
  const align = (widget.textAlign as 'left' | 'center' | 'right') || 'left';
  return (
    <div className={`cp-section-header ${sizeClass}`} style={{ textAlign: align }}>
      <div
        className="cp-section-header-title"
        style={widget.color ? { color: widget.color } : undefined}
      >
        {widget.title}
      </div>
      {widget.subtitle && <div className="cp-section-header-sub muted-xs">{widget.subtitle}</div>}
    </div>
  );
}

export function ClockWidgetView({ widget }: { widget: CustomWidgetDefinition }) {
  const [now, setNow] = useState(() => new Date());

  useEffect(() => {
    const timer = window.setInterval(() => setNow(new Date()), 1000);
    return () => window.clearInterval(timer);
  }, []);

  const isUtc = (widget.timezoneMode || 'Local').toLowerCase() === 'utc';
  const showSeconds = widget.showSeconds !== false;
  const showDate = Boolean(widget.showDate);

  const timeStr = useMemo(() => {
    const pad = (n: number) => String(n).padStart(2, '0');
    const h = isUtc ? now.getUTCHours() : now.getHours();
    const m = isUtc ? now.getUTCMinutes() : now.getMinutes();
    const s = isUtc ? now.getUTCSeconds() : now.getSeconds();
    return showSeconds ? `${pad(h)}:${pad(m)}:${pad(s)}` : `${pad(h)}:${pad(m)}`;
  }, [now, isUtc, showSeconds]);

  const dateStr = useMemo(() => {
    if (!showDate) return '';
    return isUtc
      ? now.toISOString().slice(0, 10) + ' UTC'
      : now.toLocaleDateString();
  }, [now, isUtc, showDate]);

  return (
    <div className="cp-clock-body">
      <div className="cp-clock-zone mono">{isUtc ? 'UTC / ZULU' : 'LOCAL'}</div>
      <div
        className="cp-clock-time mono"
        style={widget.color ? { color: widget.color } : undefined}
      >
        {timeStr}
      </div>
      {dateStr && <div className="cp-clock-date mono muted-xs">{dateStr}</div>}
    </div>
  );
}

export function NavLinkButtonWidget({
  widget,
  onNavigate,
}: {
  widget: CustomWidgetDefinition;
  onNavigate?: InfraWidgetContext['onNavigate'];
}) {
  const view = widget.binding.navTargetView || 'panels';
  const panelId = widget.binding.navTargetPanelId || undefined;
  const deviceId = widget.binding.navTargetDeviceId || undefined;

  return (
    <div className="cp-action-body">
      <button
        type="button"
        className="btn btn-secondary cp-action-btn"
        style={widget.color ? { borderColor: widget.color, color: widget.color } : undefined}
        onClick={() =>
          onNavigate?.({
            view,
            panelId,
            deviceId,
          })
        }
      >
        {widget.title} →
      </button>
      <span className="muted-xs mono">
        {panelId ? `Panel: ${panelId}` : view === 'topology' ? 'Signal Flow' : `Vista: ${view}`}
      </span>
    </div>
  );
}

export function HealthHeartbeatWidget({
  widget,
  ctx,
}: {
  widget: CustomWidgetDefinition;
  ctx: InfraWidgetContext;
}) {
  const devId = widget.binding.deviceId ?? '';
  const device = ctx.devices.find((d) => d.id === devId);
  const params = ctx.parametersByDevice[devId] ?? [];
  const activeAlarms = ctx.alarms.filter(
    (a) => a.state === 'Active' && a.deviceId.toLowerCase() === devId.toLowerCase(),
  );

  if (!device) {
    return <div className="cp-empty-widget muted-xs">Selecciona un equipo para vigilar.</div>;
  }

  const latestTs = params.reduce<number>((max, p) => {
    const ms = Date.parse(p.timestamp || '');
    return Number.isFinite(ms) && ms > max ? ms : max;
  }, 0);
  const ageSec = latestTs > 0 ? Math.max(0, Math.round((Date.now() - latestTs) / 1000)) : null;

  const isConnected = device.connectionState === 'Connected';
  const hasCrit = activeAlarms.some((a) => a.severity === 'Critical');
  const ledTone = !isConnected || hasCrit ? 'critical' : activeAlarms.length > 0 ? 'warning' : 'ok';

  return (
    <div className="cp-health-body">
      <div className="cp-alarm-status-row">
        <span className={`cp-led cp-led-${ledTone}`} />
        <strong>{device.name}</strong>
        <span className="mono muted-xs">{device.connectionState}</span>
      </div>
      <div className="cp-health-meta mono muted-xs">
        <span>{device.endpoint}</span>
        <span>Alarmas: {activeAlarms.length}</span>
        <span>{ageSec !== null ? `Último dato: ${ageSec}s` : 'Sin muestras'}</span>
      </div>
    </div>
  );
}

export function SignalPathMiniWidget({
  widget,
  ctx,
}: {
  widget: CustomWidgetDefinition;
  ctx: InfraWidgetContext;
}) {
  const [loadedEdges, setLoadedEdges] = useState<TopologyEdge[] | null>(null);
  const [fetchErr, setFetchErr] = useState<string | null>(null);

  useEffect(() => {
    if (ctx.topologyEdges && ctx.topologyEdges.length > 0) return;
    let cancelled = false;
    apiClient
      .getTopology()
      .then((layout) => {
        if (!cancelled) setLoadedEdges(layout.edges ?? []);
      })
      .catch((err) => {
        if (!cancelled) setFetchErr(err instanceof Error ? err.message : String(err));
      });
    return () => {
      cancelled = true;
    };
  }, [ctx.topologyEdges]);

  const devId = widget.binding.deviceId ?? '';
  if (!devId) {
    return <div className="cp-empty-widget muted-xs">Selecciona un equipo origen/destino.</div>;
  }

  const edges = ctx.topologyEdges && ctx.topologyEdges.length > 0 ? ctx.topologyEdges : (loadedEdges ?? []);
  if (fetchErr) {
    return <div className="inline-error">{fetchErr}</div>;
  }

  const portIndex = widget.binding.portIndex ?? 0;
  const isOutputPort = (widget.binding.portDirection || 'Output') === 'Output';
  const trace = traceSignalPath(edges, ctx.crosspointsByDevice, ctx.portsByDevice, {
    kind: 'node',
    nodeId: devId,
    portIndex,
    isOutputPort,
  });

  if (trace.hops.length === 0) {
    return (
      <div className="cp-empty-widget muted-xs">
        Sin ruta trazada para {devId} ({isOutputPort ? 'OUT' : 'IN'} {portIndex + 1}).
      </div>
    );
  }

  return (
    <div className="cp-signal-path-strip">
      {trace.hops.map((hop, idx) => {
        const dev = ctx.devices.find((d) => d.id === hop.nodeId);
        const hasAlarm = ctx.alarms.some(
          (a) => a.state === 'Active' && a.deviceId === hop.nodeId,
        );
        return (
          <div key={`${hop.nodeId}-${idx}`} className="cp-signal-hop-wrap">
            {idx > 0 && <span className="cp-signal-arrow">→</span>}
            <div className={`cp-signal-hop ${hasAlarm ? 'has-alarm' : ''} ${hop.direction === 'origin' ? 'is-origin' : ''}`}>
              <strong>{dev?.name || hop.nodeId}</strong>
              {hop.portLabel && <span className="mono muted-xs">{hop.portLabel}</span>}
            </div>
          </div>
        );
      })}
    </div>
  );
}

function findParam(params: Parameter[], candidates: string[]): Parameter | undefined {
  for (const key of candidates) {
    const low = key.toLowerCase();
    const match = params.find(
      (p) => p.id.toLowerCase() === low || p.id.toLowerCase().includes(low),
    );
    if (match) return match;
  }
  return undefined;
}

export function PowerSummaryWidget({
  widget,
  ctx,
}: {
  widget: CustomWidgetDefinition;
  ctx: InfraWidgetContext;
}) {
  const devId = widget.binding.deviceId ?? '';
  const params = ctx.parametersByDevice[devId] ?? [];

  if (!devId) {
    return <div className="cp-empty-widget muted-xs">Selecciona un equipo SAI / Energía.</div>;
  }

  const batteryStatus = findParam(params, ['ups_battery_status', 'battery_status']);
  const charge = findParam(params, ['ups_charge_remaining', 'charge_remaining', 'battery_charge']);
  const temp = findParam(params, ['ups_battery_temp', 'battery_temp', 'temp']);
  const outputSource = findParam(params, ['ups_output_source', 'output_source']);
  const minsLeft = findParam(params, ['ups_estimated_minutes_remaining', 'minutes_remaining']);
  const activeAlarms = findParam(params, ['ups_alarms_present', 'alarms_present']);

  const chargeNum = Number(charge?.value);
  const chargePct = Number.isFinite(chargeNum) ? Math.max(0, Math.min(100, chargeNum)) : null;
  const isOnBattery = String(outputSource?.value ?? '').toLowerCase().includes('battery');

  return (
    <div className="cp-power-summary">
      <div className="cp-power-grid">
        <div className="cp-power-card">
          <span className="muted-xs">Fuente Salida</span>
          <strong className={`mono ${isOnBattery ? 'cp-tone-warning' : 'cp-tone-ok'}`}>
            {String(outputSource?.value ?? '—')}
          </strong>
        </div>
        <div className="cp-power-card">
          <span className="muted-xs">Batería</span>
          <strong className="mono">{String(batteryStatus?.value ?? '—')}</strong>
        </div>
        <div className="cp-power-card">
          <span className="muted-xs">Carga Restante</span>
          <strong className="mono">
            {charge?.value !== undefined ? `${charge.value}%` : '—'}
          </strong>
        </div>
        <div className="cp-power-card">
          <span className="muted-xs">Temp / Auton.</span>
          <strong className="mono">
            {temp?.value !== undefined ? `${temp.value}${temp.unit || '°C'}` : '—'}
            {minsLeft?.value !== undefined ? ` · ${minsLeft.value}m` : ''}
          </strong>
        </div>
      </div>
      {chargePct !== null && (
        <div className="cp-gauge-track">
          <div
            className={`cp-gauge-fill ${chargePct < 30 ? 'cp-fill-critical' : chargePct < 60 ? 'cp-fill-warning' : ''}`}
            style={{ width: `${chargePct}%` }}
          />
        </div>
      )}
      {activeAlarms && Number(activeAlarms.value) > 0 && (
        <div className="cp-tone-critical mono" style={{ fontSize: '0.72rem' }}>
          Alertas SAI activas: {String(activeAlarms.value)}
        </div>
      )}
    </div>
  );
}

export function SwitchPortStripWidget({
  widget,
  ctx,
}: {
  widget: CustomWidgetDefinition;
  ctx: InfraWidgetContext;
}) {
  const devId = widget.binding.deviceId ?? '';
  const params = ctx.parametersByDevice[devId] ?? [];
  const portCount = Math.max(4, Math.min(48, widget.binding.portCount ?? 16));
  const prefix = (widget.binding.portPrefix || 'if_oper_status').trim().toLowerCase();
  const criticalSet = new Set(widget.binding.criticalPorts ?? []);

  if (!devId) {
    return <div className="cp-empty-widget muted-xs">Selecciona un Switch de red.</div>;
  }

  const matching = params.filter((p) => p.id.toLowerCase().includes(prefix));
  const ports = Array.from({ length: portCount }, (_, idx) => {
    const portNum = idx + 1;
    const byPortIndex = matching.find((p) => p.portIndex === idx);
    const bySuffix = matching.find(
      (p) =>
        p.id.endsWith(`_${portNum}`) ||
        p.id.endsWith(`.${portNum}`) ||
        p.id.endsWith(`_${idx}`),
    );
    const param = byPortIndex ?? bySuffix;
    const valStr = String(param?.value ?? '').toLowerCase();
    const isUp = valStr === 'up' || valStr === '1' || valStr === 'true';
    const isDown = valStr === 'down' || valStr === '2' || valStr === 'false';
    const isCrit = criticalSet.has(portNum) && isDown;
    return { portNum, param, isUp, isDown, isCrit };
  });

  return (
    <div className="cp-switch-strip">
      {ports.map((p) => {
        const cls = p.isCrit
          ? 'is-critical'
          : p.isUp
            ? 'is-up'
            : p.isDown
              ? 'is-down'
              : 'is-unknown';
        return (
          <div
            key={p.portNum}
            className={`cp-switch-port ${cls}`}
            title={`Puerto ${p.portNum}: ${p.param ? `${p.param.name} = ${p.param.value}` : 'Sin datos'}`}
          >
            <span className="cp-switch-port-num mono">{p.portNum}</span>
          </div>
        );
      })}
    </div>
  );
}

export function DualAreaChartWidget({
  widget,
  ctx,
}: {
  widget: CustomWidgetDefinition;
  ctx: InfraWidgetContext;
}) {
  const dev1 = widget.binding.deviceId ?? '';
  const pid1 = widget.binding.parameterId ?? '';
  const dev2 = widget.binding.secondaryDeviceId || dev1;
  const pid2 = widget.binding.secondaryParameterId ?? '';

  const p1 = (ctx.parametersByDevice[dev1] ?? []).find((p) => p.id === pid1);
  const p2 = (ctx.parametersByDevice[dev2] ?? []).find((p) => p.id === pid2);

  const [history, setHistory] = useState<{ t: string; rx: number; tx: number }[]>([]);

  useEffect(() => {
    const v1 = p1 ? Number(p1.value) : Number.NaN;
    const v2 = p2 ? Number(p2.value) : Number.NaN;
    if (Number.isNaN(v1) && Number.isNaN(v2)) return;
    const label = new Date(p1?.timestamp || p2?.timestamp || Date.now()).toLocaleTimeString();
    setHistory((prev) => [
      ...prev.slice(-29),
      {
        t: label,
        rx: Number.isFinite(v1) ? v1 : 0,
        tx: Number.isFinite(v2) ? v2 : 0,
      },
    ]);
  }, [p1, p2]);

  if (history.length === 0) {
    return (
      <div className="cp-empty-widget muted-xs">
        Esperando muestras RX/TX ({pid1 || '—'} / {pid2 || '—'})…
      </div>
    );
  }

  return (
    <div style={{ width: '100%', height: '100%', display: 'flex', flexDirection: 'column', gap: '0.25rem' }}>
      <div className="cp-dual-readout mono muted-xs">
        <span style={{ color: '#38bdf8' }}>
          {p1?.name || 'RX'}: {p1?.value !== undefined && p1?.value !== null ? String(p1.value) : '—'} {p1?.unit || ''}
        </span>
        <span style={{ color: '#f472b6' }}>
          {p2?.name || 'TX'}: {p2?.value !== undefined && p2?.value !== null ? String(p2.value) : '—'} {p2?.unit || ''}
        </span>
      </div>
      <div style={{ flex: '1 1 auto', minHeight: 100 }}>
        <ResponsiveContainer width="100%" height="100%">
          <AreaChart data={history} margin={{ top: 4, right: 8, left: -18, bottom: 2 }}>
            <CartesianGrid strokeDasharray="3 3" stroke="#1e293b" />
            <XAxis dataKey="t" hide />
            <YAxis tick={{ fontSize: 10, fill: '#94a3b8' }} />
            <Tooltip
              contentStyle={{ background: '#0f172a', border: '1px solid #334155', fontSize: '0.75rem' }}
            />
            <Area
              type="monotone"
              dataKey="rx"
              stroke="#38bdf8"
              fill="rgba(56, 189, 248, 0.2)"
              isAnimationActive={false}
            />
            <Area
              type="monotone"
              dataKey="tx"
              stroke="#f472b6"
              fill="rgba(244, 114, 182, 0.2)"
              isAnimationActive={false}
            />
          </AreaChart>
        </ResponsiveContainer>
      </div>
    </div>
  );
}
