import type { WidgetPlugin, WidgetRendererProps } from '../registry/types';
import { ParameterThresholdFields } from './ParameterThresholdFields';

export function KpiGaugeWidget({ widget, ctx }: WidgetRendererProps) {
  const deviceId = widget.binding.deviceId ?? '';
  const deviceParams = ctx.parametersByDevice[deviceId] ?? [];
  const param = widget.binding.parameterId
    ? deviceParams.find((p) => p.id === widget.binding.parameterId)
    : undefined;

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
            style={{
              width: `${pct}%`,
              backgroundColor: tone === 'ok' && widget.color ? widget.color : undefined,
            }}
          />
        </div>
      )}
      <div className="cp-kpi-meta muted-xs mono">
        {widget.binding.deviceId || 'Sin equipo'} · {widget.binding.parameterId || 'Sin variable'}
      </div>
    </div>
  );
}

export const kpiGaugeWidget: WidgetPlugin = {
  type: 'KpiGauge',
  label: '+ KPI / Gauge',
  defaultTitle: 'Medidor',
  category: 'telemetry',
  defaultGrid: { colSpan: 4, rowSpan: 1 },
  defaultCanvas: { width: 304, height: 192 },
  Renderer: KpiGaugeWidget,
  Inspector: ParameterThresholdFields,
};
