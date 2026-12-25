import type { WidgetInspectorProps } from '../registry/types';

export function ParameterThresholdFields({
  widget,
  runtime,
  onUpdateWidget,
}: WidgetInspectorProps) {
  const deviceParams =
    (widget.binding.deviceId ? runtime.parametersByDevice[widget.binding.deviceId] : []) ?? [];

  return (
    <>
      <label>
        Variable / Parámetro (SNMP / Protocolo)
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
          <option value="">Seleccionar variable…</option>
          {deviceParams.map((p) => (
            <option key={p.id} value={p.id}>
              {p.name} ({p.id})
            </option>
          ))}
        </select>
      </label>
      <div className="form-row">
        <label>
          Aviso (&gt;=)
          <input
            type="number"
            value={widget.warningThreshold ?? ''}
            onChange={(e) =>
              onUpdateWidget(widget.id, {
                warningThreshold: e.target.value === '' ? null : Number(e.target.value),
              })
            }
          />
        </label>
        <label>
          Crítico (&gt;=)
          <input
            type="number"
            value={widget.criticalThreshold ?? ''}
            onChange={(e) =>
              onUpdateWidget(widget.id, {
                criticalThreshold: e.target.value === '' ? null : Number(e.target.value),
              })
            }
          />
        </label>
      </div>
    </>
  );
}
