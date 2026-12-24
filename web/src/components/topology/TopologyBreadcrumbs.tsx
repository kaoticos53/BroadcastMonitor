import type {
  BoundaryMismatch,
  TopologyBreadcrumbItem,
  TopologyViewLevel,
} from '../../types/broadcast';

interface TopologyBreadcrumbsProps {
  breadcrumbs: TopologyBreadcrumbItem[];
  activeTopologyId: string;
  activeTopologyName: string;
  activeViewLevel: TopologyViewLevel;
  mismatches: BoundaryMismatch[];
  canEdit: boolean;
  onNavigate: (topologyId: string) => void;
  onSyncBoundaries?: () => void;
}

export function TopologyBreadcrumbs({
  breadcrumbs,
  activeTopologyId,
  activeTopologyName,
  activeViewLevel,
  mismatches,
  canEdit,
  onNavigate,
  onSyncBoundaries,
}: TopologyBreadcrumbsProps) {
  const items: TopologyBreadcrumbItem[] =
    breadcrumbs.length > 0
      ? breadcrumbs
      : [{ id: activeTopologyId, name: activeTopologyName, viewLevel: activeViewLevel }];

  return (
    <nav className="bc-breadcrumbs" aria-label="Navegación jerárquica de diagramas">
      <div className="bc-breadcrumbs-trail">
        <span className={`bc-level-pill mono ${activeViewLevel === 'Macro' ? 'bc-level-macro' : 'bc-level-detail'}`}>
          {activeViewLevel.toUpperCase()}
        </span>
        {items.map((item, idx) => {
          const isLast = idx === items.length - 1;
          return (
            <span key={item.id} className="bc-crumb-item">
              {idx > 0 && <span className="bc-crumb-sep">&gt;</span>}
              {isLast ? (
                <strong className="bc-crumb-current">{item.name}</strong>
              ) : (
                <button
                  type="button"
                  className="bc-crumb-link"
                  onClick={() => onNavigate(item.id)}
                >
                  {item.name}
                </button>
              )}
            </span>
          );
        })}
      </div>

      {mismatches.length > 0 && (
        <div className="bc-boundary-alert">
          <span className="badge badge-warning" title={mismatches.map((m) => m.reason).join('\n')}>
            {mismatches.length} desajuste{mismatches.length === 1 ? '' : 's'} frontera
          </span>
          {canEdit && onSyncBoundaries && (
            <button type="button" className="btn btn-secondary btn-sm" onClick={onSyncBoundaries}>
              Sync Boundaries
            </button>
          )}
        </div>
      )}
    </nav>
  );
}
