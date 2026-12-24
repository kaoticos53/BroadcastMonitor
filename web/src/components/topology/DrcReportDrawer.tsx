import { useMemo, useState } from 'react';
import type { DrcFinding, DrcSeverity, TopologyDrcReport } from '../../types/broadcast';

interface DrcReportDrawerProps {
  open: boolean;
  loading: boolean;
  report: TopologyDrcReport | null;
  error: string | null;
  onRefresh: () => void;
  onClose: () => void;
  onNavigateFinding: (finding: DrcFinding) => void;
}

export function DrcReportDrawer({
  open,
  loading,
  report,
  error,
  onRefresh,
  onClose,
  onNavigateFinding,
}: DrcReportDrawerProps) {
  const [severityFilter, setSeverityFilter] = useState<'All' | DrcSeverity>('All');

  const filtered = useMemo(() => {
    const list = report?.findings ?? [];
    if (severityFilter === 'All') return list;
    return list.filter((f) => f.severity === severityFilter);
  }, [report, severityFilter]);

  if (!open) return null;

  return (
    <section className="drc-drawer" aria-label="Design Rule Check (DRC) Global">
      <div className="drc-drawer-header">
        <div className="drc-drawer-title">
          <strong>DRC Global de Planta</strong>
          {report && (
            <div className="drc-counts">
              <span className="badge badge-critical">{report.errorCount} Errores</span>
              <span className="badge badge-warning">{report.warningCount} Avisos</span>
              <span className="badge badge-info">{report.infoCount} Info</span>
            </div>
          )}
        </div>

        <div className="drc-drawer-actions">
          <div className="bc-filter-pills">
            {(['All', 'Error', 'Warning', 'Info'] as const).map((sev) => (
              <button
                key={sev}
                type="button"
                className={`bc-filter-pill ${severityFilter === sev ? 'bc-filter-pill-active' : ''}`}
                onClick={() => setSeverityFilter(sev)}
              >
                {sev === 'All' ? 'Todos' : sev}
              </button>
            ))}
          </div>
          <button
            type="button"
            className="btn btn-secondary btn-xs"
            disabled={loading}
            onClick={onRefresh}
          >
            {loading ? 'Auditando…' : 'Re-auditar'}
          </button>
          <button type="button" className="btn btn-secondary btn-xs" onClick={onClose}>
            Cerrar
          </button>
        </div>
      </div>

      {error && <p className="inline-error">{error}</p>}

      <div className="drc-findings-list">
        {filtered.length === 0 ? (
          <p className="muted-xs" style={{ padding: '0.5rem' }}>
            {loading
              ? 'Ejecutando reglas DRC en todas las hojas…'
              : 'Sin hallazgos para este filtro. La topología cumple las reglas DRC.'}
          </p>
        ) : (
          filtered.map((f, idx) => (
            <button
              key={`${f.ruleCode}-${f.topologyId}-${f.nodeId ?? ''}-${f.edgeId ?? ''}-${idx}`}
              type="button"
              className={`drc-finding-row drc-sev-${f.severity.toLowerCase()}`}
              onClick={() => onNavigateFinding(f)}
            >
              <span className="drc-finding-badge mono">{f.ruleCode}</span>
              <span className="drc-finding-sheet mono">{f.topologyName}</span>
              <span className="drc-finding-msg">{f.message}</span>
            </button>
          ))
        )}
      </div>
    </section>
  );
}
