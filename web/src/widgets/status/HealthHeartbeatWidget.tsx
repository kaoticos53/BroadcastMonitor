import type { WidgetPlugin, WidgetRendererProps } from '../registry/types';

export function HealthHeartbeatWidget({ widget, ctx }: WidgetRendererProps) {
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
  const ledTone =
    !isConnected || hasCrit ? 'critical' : activeAlarms.length > 0 ? 'warning' : 'ok';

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

export const healthHeartbeatWidget: WidgetPlugin = {
  type: 'HealthHeartbeat',
  label: '+ Salud / Latido',
  defaultTitle: 'Estado Equipo',
  category: 'status',
  defaultGrid: { colSpan: 4, rowSpan: 1 },
  defaultCanvas: { width: 304, height: 192 },
  Renderer: HealthHeartbeatWidget,
};
