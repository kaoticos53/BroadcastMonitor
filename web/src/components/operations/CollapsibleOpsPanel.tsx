import type { ReactNode } from 'react';

interface CollapsibleOpsPanelProps {
  panelId: string;
  title: string;
  collapsed: boolean;
  canMoveUp: boolean;
  canMoveDown: boolean;
  onToggleCollapse: () => void;
  onMoveUp: () => void;
  onMoveDown: () => void;
  onDropReorder?: (draggedPanelId: string, targetPanelId: string) => void;
  children: ReactNode;
}

export function CollapsibleOpsPanel({
  panelId,
  title,
  collapsed,
  canMoveUp,
  canMoveDown,
  onToggleCollapse,
  onMoveUp,
  onMoveDown,
  onDropReorder,
  children,
}: CollapsibleOpsPanelProps) {
  return (
    <div
      className={`ops-panel-wrapper ${collapsed ? 'is-collapsed' : ''}`}
      data-ops-panel-id={panelId}
      onDragOver={(e) => {
        if (onDropReorder) e.preventDefault();
      }}
      onDrop={(e) => {
        if (!onDropReorder) return;
        e.preventDefault();
        const dragged = e.dataTransfer.getData('text/ops-panel-id');
        if (dragged && dragged !== panelId) {
          onDropReorder(dragged, panelId);
        }
      }}
    >
      <div
        className="ops-panel-bar"
        draggable={Boolean(onDropReorder)}
        onDragStart={(e) => {
          e.dataTransfer.setData('text/ops-panel-id', panelId);
          e.dataTransfer.effectAllowed = 'move';
        }}
      >
        <button
          type="button"
          className="ops-collapse-btn"
          aria-expanded={!collapsed}
          onClick={onToggleCollapse}
          title={collapsed ? `Expandir ${title}` : `Colapsar ${title}`}
        >
          <span className="ops-chevron">{collapsed ? '▸' : '▾'}</span>
          <span className="ops-panel-title">{title}</span>
        </button>

        <div className="ops-panel-actions">
          <button
            type="button"
            className="btn btn-secondary btn-xs"
            disabled={!canMoveUp}
            onClick={onMoveUp}
            title={`Subir ${title}`}
            aria-label={`Subir ${title}`}
          >
            ↑
          </button>
          <button
            type="button"
            className="btn btn-secondary btn-xs"
            disabled={!canMoveDown}
            onClick={onMoveDown}
            title={`Bajar ${title}`}
            aria-label={`Bajar ${title}`}
          >
            ↓
          </button>
        </div>
      </div>

      {!collapsed && <div className="ops-panel-content">{children}</div>}
    </div>
  );
}
