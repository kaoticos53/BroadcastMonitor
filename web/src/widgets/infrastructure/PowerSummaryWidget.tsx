import type { Parameter } from '../../types/broadcast';
import type { WidgetPlugin, WidgetRendererProps } from '../registry/types';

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

export function PowerSummaryWidget({ widget, ctx }: WidgetRendererProps) {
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

export const powerSummaryWidget: WidgetPlugin = {
  type: 'PowerSummary',
  label: '+ Energía / SAI',
  defaultTitle: 'Resumen SAI',
  category: 'infrastructure',
  defaultGrid: { colSpan: 6, rowSpan: 1 },
  defaultCanvas: { width: 384, height: 224 },
  Renderer: PowerSummaryWidget,
};
