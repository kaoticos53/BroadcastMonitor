import type {
  WidgetInspectorProps,
  WidgetPlugin,
  WidgetRendererProps,
} from '../registry/types';

export function SwitchPortStripWidget({ widget, ctx }: WidgetRendererProps) {
  const devId = widget.binding.deviceId ?? '';
  const params = ctx.parametersByDevice[devId] ?? [];
  const portCount = Math.max(4, Math.min(48, widget.binding.portCount ?? 16));
  const prefix = (widget.binding.portPrefix || 'if_oper_status').trim().toLowerCase();
  const criticalSet = new Set(widget.binding.criticalPorts ?? []);

  if (!devId) {
    return <div className="cp-empty-widget muted-xs">Selecciona un Switch de red.</div>;
  }

  const matching = params.filter((p) => p.id.toLowerCase().includes(prefix));
  const ports = Array.from({ length: portCount }, (_, idx) => {
    const portNum = idx + 1;
    const byPortIndex = matching.find((p) => p.portIndex === idx);
    const bySuffix = matching.find(
      (p) =>
        p.id.endsWith(`_${portNum}`) ||
        p.id.endsWith(`.${portNum}`) ||
        p.id.endsWith(`_${idx}`),
    );
    const param = byPortIndex ?? bySuffix;
    const valStr = String(param?.value ?? '').toLowerCase();
    const isUp = valStr === 'up' || valStr === '1' || valStr === 'true';
    const isDown = valStr === 'down' || valStr === '2' || valStr === 'false';
    const isCrit = criticalSet.has(portNum) && isDown;
    return { portNum, param, isUp, isDown, isCrit };
  });

  return (
    <div className="cp-switch-strip">
      {ports.map((p) => {
        const cls = p.isCrit
          ? 'is-critical'
          : p.isUp
            ? 'is-up'
            : p.isDown
              ? 'is-down'
              : 'is-unknown';
        return (
          <div
            key={p.portNum}
            className={`cp-switch-port ${cls}`}
            title={`Puerto ${p.portNum}: ${p.param ? `${p.param.name} = ${p.param.value}` : 'Sin datos'}`}
          >
            <span className="cp-switch-port-num mono">{p.portNum}</span>
          </div>
        );
      })}
    </div>
  );
}

function SwitchPortStripInspector({ widget, onUpdateWidget }: WidgetInspectorProps) {
  return (
    <>
      <div className="form-row">
        <label>
          Nº Puertos
          <input
            type="number"
            min={4}
            max={48}
            value={widget.binding.portCount ?? 16}
            onChange={(e) =>
              onUpdateWidget(widget.id, {
                binding: {
                  ...widget.binding,
                  portCount: Math.max(4, Math.min(48, Number(e.target.value) || 16)),
                },
              })
            }
          />
        </label>
        <label>
          Prefijo parámetro
          <input
            type="text"
            value={widget.binding.portPrefix ?? 'if_oper_status'}
            onChange={(e) =>
              onUpdateWidget(widget.id, {
                binding: {
                  ...widget.binding,
                  portPrefix: e.target.value || null,
                },
              })
            }
          />
        </label>
      </div>
      <label>
        Puertos críticos (ej. 1, 2, 24)
        <input
          type="text"
          value={(widget.binding.criticalPorts ?? []).join(', ')}
          onChange={(e) =>
            onUpdateWidget(widget.id, {
              binding: {
                ...widget.binding,
                criticalPorts: e.target.value
                  .split(',')
                  .map((s) => Number(s.trim()))
                  .filter((n) => Number.isInteger(n) && n > 0),
              },
            })
          }
        />
      </label>
    </>
  );
}

export const switchPortStripWidget: WidgetPlugin = {
  type: 'SwitchPortStrip',
  label: '+ Puertos Switch',
  defaultTitle: 'Puertos Switch',
  category: 'infrastructure',
  defaultGrid: { colSpan: 6, rowSpan: 1 },
  defaultCanvas: { width: 480, height: 192 },
  createDefaults: () => ({
    binding: {
      portCount: 16,
      portPrefix: 'if_oper_status',
    },
  }),
  Renderer: SwitchPortStripWidget,
  Inspector: SwitchPortStripInspector,
};
