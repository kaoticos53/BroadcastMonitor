import type {
  WidgetInspectorProps,
  WidgetPlugin,
  WidgetRendererProps,
} from '../registry/types';

export function GroupFrameWidget({ widget }: WidgetRendererProps) {
  return (
    <div
      className="cp-group-frame-inner"
      style={widget.color ? { borderColor: widget.color } : undefined}
    >
      <div
        className="cp-group-frame-label"
        style={widget.color ? { color: widget.color } : undefined}
      >
        {widget.title}
      </div>
      {widget.subtitle && <div className="muted-xs">{widget.subtitle}</div>}
    </div>
  );
}

function GroupFrameInspector({ widget, onUpdateWidget }: WidgetInspectorProps) {
  return (
    <label>
      Subtítulo / Nota
      <input
        type="text"
        value={widget.subtitle ?? ''}
        onChange={(e) => onUpdateWidget(widget.id, { subtitle: e.target.value || null })}
      />
    </label>
  );
}

export const groupFrameWidget: WidgetPlugin = {
  type: 'GroupFrame',
  label: '+ Marco / Grupo',
  defaultTitle: 'RACK / ZONA',
  category: 'layout',
  defaultGrid: { colSpan: 12, rowSpan: 2 },
  defaultCanvas: { width: 640, height: 320 },
  Renderer: GroupFrameWidget,
  Inspector: GroupFrameInspector,
};
