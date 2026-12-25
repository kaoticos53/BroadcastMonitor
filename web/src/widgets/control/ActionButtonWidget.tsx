import { useState } from 'react';
import { apiClient } from '../../services/apiClient';
import type {
  WidgetInspectorProps,
  WidgetPlugin,
  WidgetRendererProps,
} from '../registry/types';

export function ActionButtonWidget({ widget, ctx }: WidgetRendererProps) {
  const [busy, setBusy] = useState(false);
  const [status, setStatus] = useState<string | null>(null);

  const handleClick = async () => {
    if (!ctx.canOperate || busy) return;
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
        disabled={!ctx.canOperate || busy}
        style={
          widget.color ? { backgroundColor: widget.color, borderColor: widget.color } : undefined
        }
        onClick={() => void handleClick()}
      >
        {busy ? 'Ejecutando…' : widget.title}
      </button>
      {status && <span className="muted-xs mono">{status}</span>}
    </div>
  );
}

function ActionButtonInspector({ widget, runtime, onUpdateWidget }: WidgetInspectorProps) {
  return (
    <>
      <label>
        Acción
        <select
          value={widget.binding.actionName ?? 'PollNow'}
          onChange={(e) =>
            onUpdateWidget(widget.id, {
              binding: {
                ...widget.binding,
                actionName: e.target.value,
              },
            })
          }
        >
          <option value="PollNow">Poll Ahora (SNMP/Telemetría)</option>
          <option value="ExecuteSalvo">Ejecutar Salvo</option>
          <option value="SetIntercomKey">Pulsar Tecla Intercom</option>
          <option value="Custom">Comando Personalizado</option>
        </select>
      </label>
      {widget.binding.actionName === 'ExecuteSalvo' && (
        <label>
          Salvo
          <select
            value={widget.binding.salvoId ?? ''}
            onChange={(e) =>
              onUpdateWidget(widget.id, {
                binding: {
                  ...widget.binding,
                  salvoId: e.target.value || null,
                },
              })
            }
          >
            <option value="">Seleccionar salvo…</option>
            {runtime.salvos.map((s) => (
              <option key={s.id} value={s.id}>
                {s.name}
              </option>
            ))}
          </select>
        </label>
      )}
    </>
  );
}

export const actionButtonWidget: WidgetPlugin = {
  type: 'ActionButton',
  label: '+ Botón Acción',
  defaultTitle: 'Ejecutar Acción',
  category: 'control',
  defaultGrid: { colSpan: 4, rowSpan: 1 },
  defaultCanvas: { width: 304, height: 192 },
  Renderer: ActionButtonWidget,
  Inspector: ActionButtonInspector,
};
