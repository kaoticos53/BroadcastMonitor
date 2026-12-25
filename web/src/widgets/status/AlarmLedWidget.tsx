import { useMemo } from 'react';
import type { WidgetPlugin, WidgetRendererProps } from '../registry/types';

export function AlarmLedWidget({ widget, ctx }: WidgetRendererProps) {
  const deviceId = widget.binding.deviceId;
  const active = useMemo(
    () =>
      ctx.alarms.filter(
        (a) =>
          a.state === 'Active' &&
          (!deviceId || a.deviceId.toLowerCase() === deviceId.toLowerCase()),
      ),
    [ctx.alarms, deviceId],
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
          <span
            className={`badge ${a.severity === 'Critical' ? 'badge-critical' : 'badge-warning'}`}
          >
            {a.code}
          </span>
          <span className="muted-xs">{a.message}</span>
        </div>
      ))}
    </div>
  );
}

export const alarmLedWidget: WidgetPlugin = {
  type: 'AlarmLed',
  label: '+ Alarmas / LED',
  defaultTitle: 'Estado Alarmas',
  category: 'status',
  defaultGrid: { colSpan: 4, rowSpan: 1 },
  defaultCanvas: { width: 304, height: 192 },
  Renderer: AlarmLedWidget,
};
