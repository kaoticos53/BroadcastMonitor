import type {
  CustomPanelDefinition,
  CustomWidgetDefinition,
  PanelLayoutMode,
} from '../../types/broadcast';
import { WIDGET_REGISTRY, type WidgetRuntimeContext } from '../../widgets';

interface WidgetInspectorProps {
  widget: CustomWidgetDefinition;
  selectedCount: number;
  layoutMode: PanelLayoutMode;
  panels: CustomPanelDefinition[];
  runtime: WidgetRuntimeContext;
  hasCopiedStyle: boolean;
  onUpdateWidget: (widgetId: string, patch: Partial<CustomWidgetDefinition>) => void;
  onCopyStyle: () => void;
  onPasteStyle: () => void;
  onOpenTableEditor: (widgetId: string) => void;
}

export function WidgetInspector({
  widget: selectedWidget,
  selectedCount,
  layoutMode,
  panels,
  runtime,
  hasCopiedStyle,
  onUpdateWidget,
  onCopyStyle,
  onPasteStyle,
  onOpenTableEditor,
}: WidgetInspectorProps) {
  const PluginInspector = WIDGET_REGISTRY[selectedWidget.type]?.Inspector;

  return (
    <aside className="cp-widget-inspector" aria-label="Propiedades del Widget">
      <div className="cp-rules-header">
        <h3>
          Widget: {selectedWidget.title}
          {selectedCount > 1 ? ` (+${selectedCount - 1})` : ''}
        </h3>
        <div className="cp-cell-copy-actions">
          <button
            type="button"
            className="btn btn-secondary btn-xs"
            title="Copiar color, unidad y umbrales"
            onClick={onCopyStyle}
          >
            Copiar estilo
          </button>
          <button
            type="button"
            className="btn btn-secondary btn-xs"
            disabled={!hasCopiedStyle}
            title="Pegar estilo y umbrales en el widget seleccionado"
            onClick={onPasteStyle}
          >
            Pegar estilo
          </button>
        </div>
      </div>
      <label>
        Título
        <input
          type="text"
          value={selectedWidget.title}
          onChange={(e) => onUpdateWidget(selectedWidget.id, { title: e.target.value })}
        />
      </label>
      <label>
        Equipo origen
        <select
          value={selectedWidget.binding.deviceId ?? ''}
          onChange={(e) =>
            onUpdateWidget(selectedWidget.id, {
              binding: { ...selectedWidget.binding, deviceId: e.target.value || null },
            })
          }
        >
          <option value="">— Global / Ninguno —</option>
          {runtime.devices.map((d) => (
            <option key={d.id} value={d.id}>
              {d.name} ({d.protocol})
            </option>
          ))}
        </select>
      </label>

      {PluginInspector && (
        <PluginInspector
          widget={selectedWidget}
          panels={panels}
          runtime={runtime}
          onUpdateWidget={onUpdateWidget}
          onOpenTableEditor={onOpenTableEditor}
        />
      )}

      {layoutMode === 'Grid' ? (
        <div className="form-row">
          <label>
            Ancho (1-12 col)
            <input
              type="number"
              min={1}
              max={12}
              value={selectedWidget.colSpan}
              onChange={(e) =>
                onUpdateWidget(selectedWidget.id, {
                  colSpan: Math.max(1, Math.min(12, Number(e.target.value) || 4)),
                })
              }
            />
          </label>
          <label>
            Alto (filas)
            <input
              type="number"
              min={1}
              max={4}
              value={selectedWidget.rowSpan}
              onChange={(e) =>
                onUpdateWidget(selectedWidget.id, {
                  rowSpan: Math.max(1, Math.min(4, Number(e.target.value) || 1)),
                })
              }
            />
          </label>
        </div>
      ) : (
        <div className="form-row">
          <label>
            Ancho (px)
            <input
              type="number"
              step={16}
              value={selectedWidget.width}
              onChange={(e) =>
                onUpdateWidget(selectedWidget.id, {
                  width: Math.max(160, Number(e.target.value) || 280),
                })
              }
            />
          </label>
          <label>
            Alto (px)
            <input
              type="number"
              step={16}
              value={selectedWidget.height}
              onChange={(e) =>
                onUpdateWidget(selectedWidget.id, {
                  height: Math.max(96, Number(e.target.value) || 180),
                })
              }
            />
          </label>
        </div>
      )}
    </aside>
  );
}
