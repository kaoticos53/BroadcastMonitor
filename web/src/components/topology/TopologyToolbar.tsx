import { useRef, type ChangeEvent } from 'react';
import type {
  BoundaryMismatch,
  SignalEssence,
  TopologyBreadcrumbItem,
  TopologyDrcReport,
  TopologyEdge,
  TopologyNodePosition,
  TopologyViewLevel,
} from '../../types/broadcast';
import { SIGNAL_TYPES, getSignalTypeStyle } from '../../utils/topologyLayout';
import {
  buildCableScheduleCsv,
  buildTopologySvgString,
  downloadTextFile,
  printTopologySvg,
  sanitizeExportFileName,
} from '../../utils/topologyExport';
import type { AnyFlowNode } from './types';
import { TopologyBreadcrumbs } from './TopologyBreadcrumbs';

interface TopologyToolbarProps {
  activeTopologyId: string;
  activeTopologyName: string;
  activeViewLevel: TopologyViewLevel;
  canEdit: boolean;
  kioskMode: boolean;
  workbenchOpen: boolean;
  inspectorOpen: boolean;
  busMode: boolean;
  showImpact: boolean;
  traceMode: boolean;
  hasActiveTrace: boolean;
  drcOpen: boolean;
  drcReport: TopologyDrcReport | null;
  dirty: boolean;
  saving: boolean;
  loaded: boolean;
  autoSaveStatus: 'saved' | 'pending' | 'saving' | 'error';
  lastSavedAt: string | null;
  renamingActiveSheet: boolean;
  activeSheetNameDraft: string;
  nodes: AnyFlowNode[];
  edges: TopologyEdge[];
  nodePositionsById: Map<string, TopologyNodePosition>;
  edgeSignals: Record<string, SignalEssence | null>;
  breadcrumbs: TopologyBreadcrumbItem[];
  hierarchyMismatches: BoundaryMismatch[];
  onSetRenamingActiveSheet: (renaming: boolean) => void;
  onSetActiveSheetNameDraft: (val: string) => void;
  onRenameSheet: (targetId: string, newName: string) => void;
  onToggleWorkbench: () => void;
  onToggleViewLevel: () => void;
  onDeleteSheet: () => void;
  onToggleBusMode: () => void;
  onToggleImpact: () => void;
  onToggleTraceMode: () => void;
  onClearTrace: () => void;
  onAutoLayout: () => void;
  onOpenAutoBus: () => void;
  onRunDrc: () => void;
  onExportJson: () => void;
  onImportJson: (event: ChangeEvent<HTMLInputElement>) => void;
  onToggleInspector: () => void;
  onSave: () => void;
  onNavigateBreadcrumb: (id: string) => void;
  onSyncBoundaries: () => void;
}

export function TopologyToolbar({
  activeTopologyId,
  activeTopologyName,
  activeViewLevel,
  canEdit,
  kioskMode,
  workbenchOpen,
  inspectorOpen,
  busMode,
  showImpact,
  traceMode,
  hasActiveTrace,
  drcOpen,
  drcReport,
  dirty,
  saving,
  loaded,
  autoSaveStatus,
  lastSavedAt,
  renamingActiveSheet,
  activeSheetNameDraft,
  nodes,
  edges,
  nodePositionsById,
  edgeSignals,
  breadcrumbs,
  hierarchyMismatches,
  onSetRenamingActiveSheet,
  onSetActiveSheetNameDraft,
  onRenameSheet,
  onToggleWorkbench,
  onToggleViewLevel,
  onDeleteSheet,
  onToggleBusMode,
  onToggleImpact,
  onToggleTraceMode,
  onClearTrace,
  onAutoLayout,
  onOpenAutoBus,
  onRunDrc,
  onExportJson,
  onImportJson,
  onToggleInspector,
  onSave,
  onNavigateBreadcrumb,
  onSyncBoundaries,
}: TopologyToolbarProps) {
  const fileInputRef = useRef<HTMLInputElement | null>(null);

  return (
    <>
      <div className="panel-header topology-header">
        <div>
          <div className="topology-title-row">
            <h2>Signal Flow Topology</h2>
            {canEdit && !kioskMode && (
              renamingActiveSheet ? (
                <form
                  className="bc-inline-rename-form"
                  onSubmit={(e) => {
                    e.preventDefault();
                    const trimmed = activeSheetNameDraft.trim();
                    onSetRenamingActiveSheet(false);
                    if (trimmed && trimmed !== activeTopologyName) {
                      onRenameSheet(activeTopologyId, trimmed);
                    }
                  }}
                >
                  <input
                    type="text"
                    value={activeSheetNameDraft}
                    autoFocus
                    aria-label="Renombrar hoja actual"
                    onChange={(e) => onSetActiveSheetNameDraft(e.target.value)}
                    onKeyDown={(e) => {
                      if (e.key === 'Escape') {
                        onSetRenamingActiveSheet(false);
                      }
                    }}
                  />
                  <button type="submit" className="btn btn-primary btn-xs">
                    ✓
                  </button>
                  <button
                    type="button"
                    className="btn btn-secondary btn-xs"
                    onClick={() => onSetRenamingActiveSheet(false)}
                  >
                    ✕
                  </button>
                </form>
              ) : (
                <button
                  type="button"
                  className="btn btn-secondary btn-xs"
                  title={`Renombrar hoja actual (${activeTopologyName})`}
                  onClick={() => {
                    onSetActiveSheetNameDraft(activeTopologyName);
                    onSetRenamingActiveSheet(true);
                  }}
                >
                  ✎ {activeTopologyName}
                </button>
              )
            )}
            {!canEdit && <span className="badge badge-info">{kioskMode ? 'Kiosk' : 'Read-Only'}</span>}
          </div>
          {!kioskMode && (
            <p className="panel-subtitle">
              CAD Broadcast: arrastra equipos/puertos desde la librería · clic derecho o <kbd>A</kbd> para insertar · <kbd>Ctrl+G</kbd> encapsula.
              {lastSavedAt ? ` Guardado ${new Date(lastSavedAt).toLocaleTimeString()}.` : ''}
            </p>
          )}
        </div>

        <div className="topology-toolbar">
          {!kioskMode && (
            <button
              type="button"
              className={`btn btn-sm ${workbenchOpen ? 'btn-primary' : 'btn-secondary'}`}
              onClick={onToggleWorkbench}
            >
              {workbenchOpen ? 'Hide Workbench' : 'Workbench'}
            </button>
          )}

          {canEdit && (
            <>
              <button
                type="button"
                className="btn btn-secondary btn-sm"
                title="Cambiar nivel de vista entre Macro y Detail"
                onClick={onToggleViewLevel}
              >
                {activeViewLevel === 'Macro' ? 'Level: Macro' : 'Level: Detail'}
              </button>
              {activeTopologyId !== 'default' && (
                <button type="button" className="btn btn-secondary btn-sm" onClick={onDeleteSheet}>
                  Delete Sheet
                </button>
              )}
            </>
          )}

          <button
            type="button"
            className={`btn btn-sm ${busMode ? 'btn-primary' : 'btn-secondary'}`}
            onClick={onToggleBusMode}
          >
            {busMode ? 'Bus: On' : 'Bus: Off'}
          </button>

          <button
            type="button"
            className={`btn btn-sm ${showImpact ? 'btn-primary' : 'btn-secondary'}`}
            onClick={onToggleImpact}
          >
            {showImpact ? 'Impact: On' : 'Impact: Off'}
          </button>

          <button
            type="button"
            className={`btn btn-sm ${traceMode ? 'btn-primary' : 'btn-secondary'}`}
            onClick={onToggleTraceMode}
          >
            {traceMode ? 'Trace: On' : 'Trace Mode'}
          </button>

          {hasActiveTrace && (
            <button type="button" className="btn btn-secondary btn-sm" onClick={onClearTrace}>
              Clear Trace
            </button>
          )}

          {canEdit && (
            <>
              <button
                type="button"
                className="btn btn-secondary btn-sm"
                onClick={onAutoLayout}
                disabled={nodes.length === 0}
              >
                Auto Layout
              </button>
              <button
                type="button"
                className="btn btn-secondary btn-sm"
                title="Cableado multi-puerto rápido en bus compartido"
                disabled={nodes.length < 2}
                onClick={onOpenAutoBus}
              >
                Auto-Bus
              </button>
            </>
          )}

          {!kioskMode && (
            <button
              type="button"
              className={`btn btn-sm ${drcOpen ? 'btn-primary' : 'btn-secondary'}`}
              title="Design Rule Check (DRC) global de planta"
              onClick={onRunDrc}
            >
              DRC
              {drcReport && (drcReport.errorCount > 0 || drcReport.warningCount > 0)
                ? ` (${drcReport.errorCount}E/${drcReport.warningCount}W)`
                : ''}
            </button>
          )}

          <button type="button" className="btn btn-secondary btn-sm" onClick={onExportJson}>
            JSON
          </button>

          <button
            type="button"
            className="btn btn-secondary btn-sm"
            title="Exportar esquema vectorial SVG con cajetín broadcast"
            onClick={() => {
              const svg = buildTopologySvgString({
                sheetName: activeTopologyName,
                sheetId: activeTopologyId,
                viewLevel: activeViewLevel,
                nodes,
                edges,
                nodePositionsById,
                busEnabled: busMode,
              });
              downloadTextFile(
                `${sanitizeExportFileName(activeTopologyName)}.svg`,
                svg,
                'image/svg+xml;charset=utf-8',
              );
            }}
          >
            SVG
          </button>

          <button
            type="button"
            className="btn btn-secondary btn-sm"
            title="Imprimir o guardar como PDF apaisado"
            onClick={() => {
              const svg = buildTopologySvgString({
                sheetName: activeTopologyName,
                sheetId: activeTopologyId,
                viewLevel: activeViewLevel,
                nodes,
                edges,
                nodePositionsById,
                busEnabled: busMode,
              });
              printTopologySvg(svg, `${activeTopologyName} — Signal Flow`);
            }}
          >
            PDF
          </button>

          <button
            type="button"
            className="btn btn-secondary btn-sm"
            title="Exportar listado de cables (Cable Schedule CSV)"
            onClick={() => {
              const csv = buildCableScheduleCsv({
                sheetName: activeTopologyName,
                edges,
                nodesById: nodePositionsById,
                edgeSignals,
              });
              downloadTextFile(
                `${sanitizeExportFileName(activeTopologyName)}-cable-schedule.csv`,
                csv,
                'text/csv;charset=utf-8',
              );
            }}
          >
            CSV Cables
          </button>

          {canEdit && (
            <>
              <button type="button" className="btn btn-secondary btn-sm" onClick={() => fileInputRef.current?.click()}>
                Import
              </button>
              <input
                ref={fileInputRef}
                type="file"
                accept="application/json"
                hidden
                onChange={onImportJson}
              />
            </>
          )}

          <button
            type="button"
            className="btn btn-secondary btn-sm"
            onClick={onToggleInspector}
          >
            {inspectorOpen ? 'Hide Inspector' : 'Inspector'}
          </button>

          {canEdit && (
            <span
              className={`bc-autosave-pill mono bc-autosave-${autoSaveStatus}`}
              title="Los cambios de Signal Flow se guardan automáticamente"
            >
              {autoSaveStatus === 'saving'
                ? 'Guardando…'
                : autoSaveStatus === 'pending'
                  ? 'Pendiente…'
                  : autoSaveStatus === 'error'
                    ? 'Error al guardar'
                    : lastSavedAt
                      ? `✓ ${new Date(lastSavedAt).toLocaleTimeString()}`
                      : '✓ Guardado'}
            </span>
          )}

          {canEdit && (
            <button
              type="button"
              className={`btn btn-sm ${dirty ? 'btn-primary' : 'btn-secondary'}`}
              onClick={onSave}
              disabled={saving || !loaded}
            >
              {saving ? 'Saving…' : dirty ? 'Save *' : 'Save'}
            </button>
          )}
        </div>
      </div>

      <TopologyBreadcrumbs
        breadcrumbs={breadcrumbs}
        activeTopologyId={activeTopologyId}
        activeTopologyName={activeTopologyName}
        activeViewLevel={activeViewLevel}
        mismatches={hierarchyMismatches}
        canEdit={canEdit}
        onNavigate={onNavigateBreadcrumb}
        onSyncBoundaries={onSyncBoundaries}
      />

      <div className="topology-signal-legend">
        {SIGNAL_TYPES.map((sig) => {
          const style = getSignalTypeStyle(sig);
          return (
            <span key={sig} className="legend-item">
              <span
                className="legend-line"
                style={{
                  borderTopColor: style.stroke,
                  borderTopStyle: style.strokeDasharray ? 'dashed' : 'solid',
                }}
              />
              {style.label}
            </span>
          );
        })}
        <span className="legend-item bc-nc-legend">
          <span className="bc-nc-pill mono">NC</span> No conectado
        </span>
      </div>
    </>
  );
}
