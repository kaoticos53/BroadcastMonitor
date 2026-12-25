import { useEffect, useState } from 'react';
import {
  CartesianGrid,
  Line,
  LineChart,
  ResponsiveContainer,
  Tooltip,
  XAxis,
  YAxis,
} from 'recharts';
import type { WidgetPlugin, WidgetRendererProps } from '../registry/types';
import { ParameterThresholdFields } from './ParameterThresholdFields';

export function TimeseriesChartWidget({ widget, ctx }: WidgetRendererProps) {
  const deviceId = widget.binding.deviceId ?? '';
  const deviceParams = ctx.parametersByDevice[deviceId] ?? [];
  const param = widget.binding.parameterId
    ? deviceParams.find((p) => p.id === widget.binding.parameterId)
    : undefined;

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
        Esperando muestras numéricas ({widget.binding.deviceId || '—'} /{' '}
        {widget.binding.parameterId || '—'})…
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
            contentStyle={{
              background: '#0f172a',
              border: '1px solid #334155',
              fontSize: '0.75rem',
            }}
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

export const timeseriesChartWidget: WidgetPlugin = {
  type: 'TimeseriesChart',
  label: '+ Gráfica',
  defaultTitle: 'Histórico',
  category: 'telemetry',
  defaultGrid: { colSpan: 6, rowSpan: 1 },
  defaultCanvas: { width: 304, height: 192 },
  Renderer: TimeseriesChartWidget,
  Inspector: ParameterThresholdFields,
};
