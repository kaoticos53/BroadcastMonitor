import { useEffect, useState } from 'react';
import {
  Area,
  AreaChart,
  CartesianGrid,
  ResponsiveContainer,
  Tooltip,
  XAxis,
  YAxis,
} from 'recharts';
import type {
  WidgetInspectorProps,
  WidgetPlugin,
  WidgetRendererProps,
} from '../registry/types';

export function DualAreaChartWidget({ widget, ctx }: WidgetRendererProps) {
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
    <div
      style={{
        width: '100%',
        height: '100%',
        display: 'flex',
        flexDirection: 'column',
        gap: '0.25rem',
      }}
    >
      <div className="cp-dual-readout mono muted-xs">
        <span style={{ color: '#38bdf8' }}>
          {p1?.name || 'RX'}:{' '}
          {p1?.value !== undefined && p1?.value !== null ? String(p1.value) : '—'} {p1?.unit || ''}
        </span>
        <span style={{ color: '#f472b6' }}>
          {p2?.name || 'TX'}:{' '}
          {p2?.value !== undefined && p2?.value !== null ? String(p2.value) : '—'} {p2?.unit || ''}
        </span>
      </div>
      <div style={{ flex: '1 1 auto', minHeight: 100 }}>
        <ResponsiveContainer width="100%" height="100%">
          <AreaChart data={history} margin={{ top: 4, right: 8, left: -18, bottom: 2 }}>
            <CartesianGrid strokeDasharray="3 3" stroke="#1e293b" />
            <XAxis dataKey="t" hide />
            <YAxis tick={{ fontSize: 10, fill: '#94a3b8' }} />
            <Tooltip
              contentStyle={{
                background: '#0f172a',
                border: '1px solid #334155',
                fontSize: '0.75rem',
              }}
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

function DualAreaChartInspector({ widget, runtime, onUpdateWidget }: WidgetInspectorProps) {
  const primaryParams =
    (widget.binding.deviceId ? runtime.parametersByDevice[widget.binding.deviceId] : []) ?? [];
  const secondaryParams =
    runtime.parametersByDevice[
      widget.binding.secondaryDeviceId || widget.binding.deviceId || ''
    ] ?? [];

  return (
    <>
      <label>
        Parámetro primario (RX)
        <select
          value={widget.binding.parameterId ?? ''}
          onChange={(e) =>
            onUpdateWidget(widget.id, {
              binding: {
                ...widget.binding,
                parameterId: e.target.value || null,
              },
            })
          }
        >
          <option value="">Seleccionar variable RX…</option>
          {primaryParams.map((p) => (
            <option key={p.id} value={p.id}>
              {p.name} ({p.id})
            </option>
          ))}
        </select>
      </label>
      <label>
        Equipo secundario (TX)
        <select
          value={widget.binding.secondaryDeviceId ?? ''}
          onChange={(e) =>
            onUpdateWidget(widget.id, {
              binding: {
                ...widget.binding,
                secondaryDeviceId: e.target.value || null,
              },
            })
          }
        >
          <option value="">— Mismo equipo —</option>
          {runtime.devices.map((d) => (
            <option key={d.id} value={d.id}>
              {d.name}
            </option>
          ))}
        </select>
      </label>
      <label>
        Parámetro secundario (TX)
        <select
          value={widget.binding.secondaryParameterId ?? ''}
          onChange={(e) =>
            onUpdateWidget(widget.id, {
              binding: {
                ...widget.binding,
                secondaryParameterId: e.target.value || null,
              },
            })
          }
        >
          <option value="">Seleccionar variable TX…</option>
          {secondaryParams.map((p) => (
            <option key={p.id} value={p.id}>
              {p.name} ({p.id})
            </option>
          ))}
        </select>
      </label>
    </>
  );
}

export const dualAreaChartWidget: WidgetPlugin = {
  type: 'DualAreaChart',
  label: '+ Gráfica RX/TX',
  defaultTitle: 'Tráfico RX/TX',
  category: 'telemetry',
  defaultGrid: { colSpan: 6, rowSpan: 1 },
  defaultCanvas: { width: 384, height: 224 },
  Renderer: DualAreaChartWidget,
  Inspector: DualAreaChartInspector,
};
