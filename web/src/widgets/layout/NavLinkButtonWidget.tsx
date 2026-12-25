import type {
  WidgetInspectorProps,
  WidgetPlugin,
  WidgetRendererProps,
} from '../registry/types';

export function NavLinkButtonWidget({ widget, ctx }: WidgetRendererProps) {
  const view = widget.binding.navTargetView || 'panels';
  const panelId = widget.binding.navTargetPanelId || undefined;
  const deviceId = widget.binding.navTargetDeviceId || undefined;

  return (
    <div className="cp-action-body">
      <button
        type="button"
        className="btn btn-secondary cp-action-btn"
        style={widget.color ? { borderColor: widget.color, color: widget.color } : undefined}
        onClick={() =>
          ctx.onNavigate?.({
            view,
            panelId,
            deviceId,
          })
        }
      >
        {widget.title} →
      </button>
      <span className="muted-xs mono">
        {panelId ? `Panel: ${panelId}` : view === 'topology' ? 'Signal Flow' : `Vista: ${view}`}
      </span>
    </div>
  );
}

function NavLinkButtonInspector({
  widget,
  panels,
  runtime,
  onUpdateWidget,
}: WidgetInspectorProps) {
  return (
    <>
      <label>
        Vista destino
        <select
          value={widget.binding.navTargetView ?? 'topology'}
          onChange={(e) =>
            onUpdateWidget(widget.id, {
              binding: {
                ...widget.binding,
                navTargetView: e.target.value,
              },
            })
          }
        >
          <option value="topology">Signal Flow Topology</option>
          <option value="operations">Operaciones (Equipo)</option>
          <option value="panels">Otro Panel Personalizado</option>
        </select>
      </label>
      {widget.binding.navTargetView === 'panels' && (
        <label>
          Panel destino
          <select
            value={widget.binding.navTargetPanelId ?? ''}
            onChange={(e) =>
              onUpdateWidget(widget.id, {
                binding: {
                  ...widget.binding,
                  navTargetPanelId: e.target.value || null,
                },
              })
            }
          >
            <option value="">Seleccionar panel…</option>
            {panels
              .filter((p) => !p.isTemplate)
              .map((p) => (
                <option key={p.id} value={p.id}>
                  {p.name}
                </option>
              ))}
          </select>
        </label>
      )}
      {widget.binding.navTargetView === 'operations' && (
        <label>
          Equipo destino
          <select
            value={widget.binding.navTargetDeviceId ?? ''}
            onChange={(e) =>
              onUpdateWidget(widget.id, {
                binding: {
                  ...widget.binding,
                  navTargetDeviceId: e.target.value || null,
                },
              })
            }
          >
            <option value="">Seleccionar equipo…</option>
            {runtime.devices.map((d) => (
              <option key={d.id} value={d.id}>
                {d.name}
              </option>
            ))}
          </select>
        </label>
      )}
    </>
  );
}

export const navLinkButtonWidget: WidgetPlugin = {
  type: 'NavLinkButton',
  label: '+ Botón Navegación',
  defaultTitle: 'Ir a Vista',
  category: 'layout',
  defaultGrid: { colSpan: 4, rowSpan: 1 },
  defaultCanvas: { width: 304, height: 192 },
  createDefaults: () => ({
    binding: {
      navTargetView: 'topology',
    },
  }),
  Renderer: NavLinkButtonWidget,
  Inspector: NavLinkButtonInspector,
};
