import { useCallback, useEffect, useRef, useState, type ChangeEvent } from 'react';
import { apiClient } from '../../services/apiClient';
import type {
  AuthStatus,
  PlantConfigurationBundle,
  PlantPresetApplyResult,
  PlantPresetSummary,
} from '../../types/broadcast';

interface WorkspaceConfigsModalProps {
  open: boolean;
  authStatus: AuthStatus | null;
  onClose: () => void;
  onWorkspaceChanged: (result?: PlantPresetApplyResult) => Promise<void>;
}

export function WorkspaceConfigsModal({
  open,
  authStatus,
  onClose,
  onWorkspaceChanged,
}: WorkspaceConfigsModalProps) {
  const [presets, setPresets] = useState<PlantPresetSummary[]>([]);
  const [loading, setLoading] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [statusMsg, setStatusMsg] = useState<string | null>(null);
  const [newName, setNewName] = useState('');
  const [newDesc, setNewDesc] = useState('');
  const [confirmLoadId, setConfirmLoadId] = useState<string | null>(null);
  const [confirmReset, setConfirmReset] = useState(false);
  const fileInputRef = useRef<HTMLInputElement | null>(null);

  const isAdmin = !authStatus?.authEnabled || authStatus.role === 'Admin';

  const loadList = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const list = await apiClient.getWorkspaces();
      setPresets(list);
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    if (!open) return;
    setError(null);
    setStatusMsg(null);
    setConfirmLoadId(null);
    setConfirmReset(false);
    void loadList();
  }, [open, loadList]);

  useEffect(() => {
    if (!open) return;
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') onClose();
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [open, onClose]);

  if (!open) return null;

  const handleSaveNew = async (e: React.FormEvent) => {
    e.preventDefault();
    const trimmed = newName.trim();
    if (!trimmed || !isAdmin) return;
    setBusy(true);
    setError(null);
    setStatusMsg(null);
    try {
      const saved = await apiClient.saveWorkspace({
        name: trimmed,
        description: newDesc.trim() || null,
      });
      setNewName('');
      setNewDesc('');
      await loadList();
      setStatusMsg(
        `Configuración "${saved.name}" guardada (${saved.deviceCount} equipos · ${saved.topologyCount} esquemas).`,
      );
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusy(false);
    }
  };

  const handleOverwrite = async (preset: PlantPresetSummary) => {
    if (!isAdmin) return;
    setBusy(true);
    setError(null);
    setStatusMsg(null);
    try {
      const saved = await apiClient.saveWorkspace({
        id: preset.id,
        name: preset.name,
        description: preset.description ?? null,
      });
      await loadList();
      setStatusMsg(`Preset "${saved.name}" actualizado con el estado actual.`);
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusy(false);
    }
  };

  const handleLoad = async (preset: PlantPresetSummary) => {
    if (!isAdmin) return;
    setBusy(true);
    setError(null);
    setStatusMsg(null);
    try {
      const result = await apiClient.loadWorkspace(preset.id);
      setConfirmLoadId(null);
      await onWorkspaceChanged(result);
      setStatusMsg(
        `Cargado "${result.name}": ${result.devicesApplied} equipos, ${result.topologiesApplied} esquemas, ${result.salvosApplied} salvos, ${result.rulesApplied} reglas.` +
          (result.warnings.length > 0 ? ` Avisos: ${result.warnings.join('; ')}` : ''),
      );
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusy(false);
    }
  };

  const handleDelete = async (preset: PlantPresetSummary) => {
    if (!isAdmin) return;
    setBusy(true);
    setError(null);
    setStatusMsg(null);
    try {
      await apiClient.deleteWorkspace(preset.id);
      await loadList();
      setStatusMsg(`Configuración "${preset.name}" eliminada.`);
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusy(false);
    }
  };

  const handleExport = async () => {
    setBusy(true);
    setError(null);
    try {
      const bundle = await apiClient.exportCurrentWorkspace();
      const blob = new Blob([JSON.stringify(bundle, null, 2)], { type: 'application/json' });
      const url = URL.createObjectURL(blob);
      const link = document.createElement('a');
      link.href = url;
      link.download = `broadcast-workspace-${new Date().toISOString().slice(0, 10)}.json`;
      link.click();
      URL.revokeObjectURL(url);
      setStatusMsg('Archivo JSON exportado con toda la configuración y esquemas.');
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusy(false);
    }
  };

  const handleImportFile = async (e: ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0];
    e.target.value = '';
    if (!file || !isAdmin) return;
    setBusy(true);
    setError(null);
    setStatusMsg(null);
    try {
      const text = await file.text();
      const bundle = JSON.parse(text) as PlantConfigurationBundle;
      if (!Array.isArray(bundle.devices) || !Array.isArray(bundle.topologies)) {
        throw new Error('JSON inválido: debe contener "devices" y "topologies".');
      }
      const saveAsName = file.name.replace(/\.json$/i, '').slice(0, 60) || 'Importado';
      const resp = await apiClient.importWorkspace({
        bundle,
        saveAsName,
        description: `Importado desde ${file.name}`,
        applyNow: true,
      });
      await loadList();
      await onWorkspaceChanged(resp.result ?? undefined);
      setStatusMsg(`Importado y cargado "${resp.name}".`);
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusy(false);
    }
  };

  const handleResetEmpty = async () => {
    if (!isAdmin) return;
    setBusy(true);
    setError(null);
    setStatusMsg(null);
    try {
      const result = await apiClient.resetEmptyWorkspace();
      setConfirmReset(false);
      await onWorkspaceChanged(result);
      setStatusMsg('Proyecto en blanco creado (equipos y esquemas vaciados).');
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="modal-backdrop" role="presentation" onClick={onClose}>
      <div
        className="modal-card bc-workspace-modal"
        role="dialog"
        aria-modal="true"
        aria-label="Proyectos y Configuraciones"
        onClick={(e) => e.stopPropagation()}
      >
        <div className="modal-header">
          <div>
            <h2>Proyectos / Configuraciones</h2>
            <p className="panel-subtitle">
              Guarda y carga la planta completa: equipos, jerarquía de esquemas, etiquetas, salvos y reglas.
            </p>
          </div>
          <button type="button" className="btn btn-secondary btn-sm" onClick={onClose}>
            Cerrar
          </button>
        </div>

        {error && <p className="inline-error">{error}</p>}
        {statusMsg && <p className="inspector-ok">{statusMsg}</p>}

        {isAdmin && (
          <form className="bc-workspace-save-form" onSubmit={(e) => void handleSaveNew(e)}>
            <input
              type="text"
              placeholder="Nombre (ej. Estudio 1 — Noticias)"
              value={newName}
              onChange={(e) => setNewName(e.target.value)}
              disabled={busy}
            />
            <input
              type="text"
              placeholder="Descripción opcional"
              value={newDesc}
              onChange={(e) => setNewDesc(e.target.value)}
              disabled={busy}
            />
            <button type="submit" className="btn btn-primary btn-sm" disabled={busy || !newName.trim()}>
              Guardar actual
            </button>
          </form>
        )}

        <div className="bc-workspace-list">
          {loading ? (
            <p className="muted-xs" style={{ padding: '0.75rem' }}>Cargando configuraciones…</p>
          ) : presets.length === 0 ? (
            <p className="muted-xs" style={{ padding: '0.75rem' }}>
              Aún no hay configuraciones guardadas. Guarda la planta actual para poder cambiar entre proyectos fácilmente.
            </p>
          ) : (
            presets.map((preset) => (
              <div key={preset.id} className="bc-workspace-item">
                <div className="bc-workspace-item-meta">
                  <strong>{preset.name}</strong>
                  {preset.description && <span className="muted-xs">{preset.description}</span>}
                  <span className="mono muted-xs">
                    {preset.deviceCount} equipos · {preset.topologyCount} esquemas · {preset.salvoCount} salvos · {preset.ruleCount} reglas · {new Date(preset.updatedAt).toLocaleString()}
                  </span>
                </div>

                {isAdmin && (
                  <div className="bc-workspace-item-actions">
                    {confirmLoadId === preset.id ? (
                      <>
                        <span className="muted-xs">¿Reemplazar actual?</span>
                        <button
                          type="button"
                          className="btn btn-primary btn-sm"
                          disabled={busy}
                          onClick={() => void handleLoad(preset)}
                        >
                          Sí, cargar
                        </button>
                        <button
                          type="button"
                          className="btn btn-secondary btn-sm"
                          disabled={busy}
                          onClick={() => setConfirmLoadId(null)}
                        >
                          No
                        </button>
                      </>
                    ) : (
                      <>
                        <button
                          type="button"
                          className="btn btn-primary btn-sm"
                          disabled={busy}
                          onClick={() => setConfirmLoadId(preset.id)}
                        >
                          Cargar
                        </button>
                        <button
                          type="button"
                          className="btn btn-secondary btn-sm"
                          disabled={busy}
                          title="Sobrescribir este preset con el estado actual"
                          onClick={() => void handleOverwrite(preset)}
                        >
                          Actualizar
                        </button>
                        <button
                          type="button"
                          className="btn btn-danger btn-sm"
                          disabled={busy}
                          onClick={() => void handleDelete(preset)}
                        >
                          Eliminar
                        </button>
                      </>
                    )}
                  </div>
                )}
              </div>
            ))
          )}
        </div>

        <div className="bc-workspace-footer">
          <div className="bc-workspace-footer-group">
            <button type="button" className="btn btn-secondary btn-sm" disabled={busy} onClick={() => void handleExport()}>
              Exportar todo (.json)
            </button>
            {isAdmin && (
              <>
                <button
                  type="button"
                  className="btn btn-secondary btn-sm"
                  disabled={busy}
                  onClick={() => fileInputRef.current?.click()}
                >
                  Importar (.json)
                </button>
                <input
                  ref={fileInputRef}
                  type="file"
                  accept="application/json"
                  hidden
                  onChange={(e) => void handleImportFile(e)}
                />
              </>
            )}
          </div>

          {isAdmin && (
            <div className="bc-workspace-footer-group">
              {confirmReset ? (
                <>
                  <span className="muted-xs">¿Vaciar planta actual?</span>
                  <button
                    type="button"
                    className="btn btn-danger btn-sm"
                    disabled={busy}
                    onClick={() => void handleResetEmpty()}
                  >
                    Sí, nuevo en blanco
                  </button>
                  <button
                    type="button"
                    className="btn btn-secondary btn-sm"
                    disabled={busy}
                    onClick={() => setConfirmReset(false)}
                  >
                    Cancelar
                  </button>
                </>
              ) : (
                <button
                  type="button"
                  className="btn btn-secondary btn-sm"
                  disabled={busy}
                  onClick={() => setConfirmReset(true)}
                >
                  Nuevo proyecto en blanco
                </button>
              )}
            </div>
          )}
        </div>
      </div>
    </div>
  );
}
