import type { WidgetRendererProps } from './types';
import { WIDGET_REGISTRY } from './widgetRegistry';

export function CustomWidgetRenderer({ widget, ctx }: WidgetRendererProps) {
  const plugin = WIDGET_REGISTRY[widget.type];
  if (!plugin) {
    return <div className="muted-xs">Widget no soportado</div>;
  }
  const Renderer = plugin.Renderer;
  return <Renderer widget={widget} ctx={ctx} />;
}
