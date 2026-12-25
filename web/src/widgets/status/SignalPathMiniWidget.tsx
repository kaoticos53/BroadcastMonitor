import { useEffect, useState } from 'react';
import { apiClient } from '../../services/apiClient';
import type { TopologyEdge } from '../../types/broadcast';
import { traceSignalPath } from '../../utils/signalPath';
import type {
  WidgetInspectorProps,
  WidgetPlugin,
  WidgetRendererProps,
} from '../registry/types';

export function SignalPathMiniWidget({ widget, ctx }: WidgetRendererProps) {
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

  const edges =
    ctx.topologyEdges && ctx.topologyEdges.length > 0 ? ctx.topologyEdges : (loadedEdges ?? []);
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
            <div
              className={`cp-signal-hop ${hasAlarm ? 'has-alarm' : ''} ${hop.direction === 'origin' ? 'is-origin' : ''}`}
            >
              <strong>{dev?.name || hop.nodeId}</strong>
              {hop.portLabel && <span className="mono muted-xs">{hop.portLabel}</span>}
            </div>
          </div>
        );
      })}
    </div>
  );
}

function SignalPathMiniInspector({ widget, onUpdateWidget }: WidgetInspectorProps) {
  return (
    <div className="form-row">
      <label>
        Dirección puerto
        <select
          value={widget.binding.portDirection ?? 'Output'}
          onChange={(e) =>
            onUpdateWidget(widget.id, {
              binding: {
                ...widget.binding,
                portDirection: e.target.value,
              },
            })
          }
        >
          <option value="Output">Salida (OUT)</option>
          <option value="Input">Entrada (IN)</option>
        </select>
      </label>
      <label>
        Índice puerto (0-based)
        <input
          type="number"
          min={0}
          value={widget.binding.portIndex ?? 0}
          onChange={(e) =>
            onUpdateWidget(widget.id, {
              binding: {
                ...widget.binding,
                portIndex: Math.max(0, Number(e.target.value) || 0),
              },
            })
          }
        />
      </label>
    </div>
  );
}

export const signalPathMiniWidget: WidgetPlugin = {
  type: 'SignalPathMini',
  label: '+ Ruta Señal',
  defaultTitle: 'Ruta Signal Flow',
  category: 'status',
  defaultGrid: { colSpan: 6, rowSpan: 1 },
  defaultCanvas: { width: 480, height: 192 },
  createDefaults: () => ({
    binding: {
      portDirection: 'Output',
      portIndex: 0,
    },
  }),
  Renderer: SignalPathMiniWidget,
  Inspector: SignalPathMiniInspector,
};
