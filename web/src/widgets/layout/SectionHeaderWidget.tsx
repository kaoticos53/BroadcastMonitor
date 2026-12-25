import type {
  WidgetInspectorProps,
  WidgetPlugin,
  WidgetRendererProps,
} from '../registry/types';

export function SectionHeaderWidget({ widget }: WidgetRendererProps) {
  const sizeClass = `cp-sec-size-${widget.textSize || 'md'}`;
  const align = (widget.textAlign as 'left' | 'center' | 'right') || 'left';
  return (
    <div className={`cp-section-header ${sizeClass}`} style={{ textAlign: align }}>
      <div
        className="cp-section-header-title"
        style={widget.color ? { color: widget.color } : undefined}
      >
        {widget.title}
      </div>
      {widget.subtitle && <div className="cp-section-header-sub muted-xs">{widget.subtitle}</div>}
    </div>
  );
}

function SectionHeaderInspector({ widget, onUpdateWidget }: WidgetInspectorProps) {
  return (
    <>
      <label>
        Subtítulo / Nota
        <input
          type="text"
          value={widget.subtitle ?? ''}
          onChange={(e) => onUpdateWidget(widget.id, { subtitle: e.target.value || null })}
        />
      </label>
      <div className="form-row">
        <label>
          Tamaño
          <select
            value={widget.textSize ?? 'lg'}
            onChange={(e) => onUpdateWidget(widget.id, { textSize: e.target.value })}
          >
            <option value="sm">Pequeño</option>
            <option value="md">Mediano</option>
            <option value="lg">Grande</option>
            <option value="xl">Extra</option>
          </select>
        </label>
        <label>
          Alineación
          <select
            value={widget.textAlign ?? 'left'}
            onChange={(e) => onUpdateWidget(widget.id, { textAlign: e.target.value })}
          >
            <option value="left">Izquierda</option>
            <option value="center">Centro</option>
            <option value="right">Derecha</option>
          </select>
        </label>
      </div>
    </>
  );
}

export const sectionHeaderWidget: WidgetPlugin = {
  type: 'SectionHeader',
  label: '+ Cabecera Texto',
  defaultTitle: 'SECCIÓN',
  category: 'layout',
  defaultGrid: { colSpan: 12, rowSpan: 1 },
  defaultCanvas: { width: 304, height: 96 },
  createDefaults: () => ({
    textSize: 'lg',
    textAlign: 'left',
  }),
  Renderer: SectionHeaderWidget,
  Inspector: SectionHeaderInspector,
};
