import { useEffect, useMemo, useState } from 'react';
import type {
  WidgetInspectorProps,
  WidgetPlugin,
  WidgetRendererProps,
} from '../registry/types';

export function ClockWidget({ widget }: WidgetRendererProps) {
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
    return isUtc ? `${now.toISOString().slice(0, 10)} UTC` : now.toLocaleDateString();
  }, [now, isUtc, showDate]);

  return (
    <div className="cp-clock-body">
      <div className="cp-clock-zone mono">{isUtc ? 'UTC / ZULU' : 'LOCAL'}</div>
      <div className="cp-clock-time mono" style={widget.color ? { color: widget.color } : undefined}>
        {timeStr}
      </div>
      {dateStr && <div className="cp-clock-date mono muted-xs">{dateStr}</div>}
    </div>
  );
}

function ClockWidgetInspector({ widget, onUpdateWidget }: WidgetInspectorProps) {
  return (
    <>
      <label>
        Zona horaria
        <select
          value={widget.timezoneMode ?? 'Local'}
          onChange={(e) => onUpdateWidget(widget.id, { timezoneMode: e.target.value })}
        >
          <option value="Local">Hora Local</option>
          <option value="Utc">UTC / ZULU</option>
        </select>
      </label>
      <div className="form-row">
        <label className="cp-grid-toggle">
          <input
            type="checkbox"
            checked={widget.showSeconds !== false}
            onChange={(e) => onUpdateWidget(widget.id, { showSeconds: e.target.checked })}
          />
          <span>Segundos</span>
        </label>
        <label className="cp-grid-toggle">
          <input
            type="checkbox"
            checked={Boolean(widget.showDate)}
            onChange={(e) => onUpdateWidget(widget.id, { showDate: e.target.checked })}
          />
          <span>Fecha</span>
        </label>
      </div>
    </>
  );
}

export const clockWidget: WidgetPlugin = {
  type: 'ClockWidget',
  label: '+ Reloj MCR',
  defaultTitle: 'Reloj',
  category: 'layout',
  defaultGrid: { colSpan: 4, rowSpan: 1 },
  defaultCanvas: { width: 304, height: 192 },
  createDefaults: () => ({
    timezoneMode: 'Local',
    showSeconds: true,
  }),
  Renderer: ClockWidget,
  Inspector: ClockWidgetInspector,
};
