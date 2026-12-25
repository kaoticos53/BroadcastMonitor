import { useMemo, useState, type FormEvent } from 'react';
import type {
  Crosspoint,
  DeviceSummary,
  RoutingSalvo,
  SalvoEntry,
  SalvoExecutionResult,
  UpsertSalvoRequest,
} from '../../types/broadcast';

interface SalvoPanelProps {
  devices: DeviceSummary[];
  selectedDevice: DeviceSummary | null;
  selectedCrosspoints: Crosspoint[];
  salvos: RoutingSalvo[];
  onSave: (id: string | null, payload: UpsertSalvoRequest) => Promise<void>;
  onDelete: (salvoId: string) => Promise<void>;
  onExecute: (salvoId: string) => Promise<SalvoExecutionResult>;
}

function createEmptyEntry(defaultDeviceId: string): SalvoEntry {
  return {
    deviceId: defaultDeviceId,
    destinationIndex: 0,
    sourceIndex: 0,
    level: 'Video',
  };
}

export function SalvoPanel({
  devices,
  selectedDevice,
  selectedCrosspoints,
  salvos,
  onSave,
  onDelete,
  onExecute,
}: SalvoPanelProps) {
  const routerDevices = useMemo(
    () => devices.filter((d) => d.capabilities.includes('RouterControl')),
    [devices],
  );
  const defaultDeviceId =
    (selectedDevice?.capabilities.includes('RouterControl') ? selectedDevice.id : null) ??
    routerDevices[0]?.id ??
    '';

  const [editingId, setEditingId] = useState<string | null>(null);
  const [salvoId, setSalvoId] = useState('');
  const [name, setName] = useState('');
  const [description, setDescription] = useState('');
  const [entries, setEntries] = useState<SalvoEntry[]>([createEmptyEntry(defaultDeviceId)]);
  const [saving, setSaving] = useState(false);
  const [executingId, setExecutingId] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [lastResult, setLastResult] = useState<SalvoExecutionResult | null>(null);

  const resetForm = () => {
    setEditingId(null);
    setSalvoId('');
    setName('');
    setDescription('');
    setEntries([createEmptyEntry(defaultDeviceId)]);
    setError(null);
  };

  const handleEdit = (salvo: RoutingSalvo) => {
    setEditingId(salvo.id);
    setSalvoId(salvo.id);
    setName(salvo.name);
    setDescription(salvo.description ?? '');
    setEntries(salvo.entries.length > 0 ? salvo.entries.map((e) => ({ ...e })) : [createEmptyEntry(defaultDeviceId)]);
    setError(null);
  };

  const handleCaptureSelectedRoutes = () => {
    if (!selectedDevice || !selectedDevice.capabilities.includes('RouterControl')) return;
    if (selectedCrosspoints.length === 0) return;

    const captured: SalvoEntry[] = selectedCrosspoints.map((xpt) => ({
      deviceId: selectedDevice.id,
      destinationIndex: xpt.destinationIndex,
      sourceIndex: xpt.sourceIndex,
      level: xpt.level,
    }));
    setEntries(captured);
    if (!name.trim()) {
      setName(`${selectedDevice.name} Snapshot`);
    }
    if (!salvoId.trim() && !editingId) {
      setSalvoId(`salvo-${selectedDevice.id}-${Date.now().toString(36)}`);
    }
  };

  const updateEntry = (idx: number, patch: Partial<SalvoEntry>) => {
    setEntries((prev) => prev.map((entry, i) => (i === idx ? { ...entry, ...patch } : entry)));
  };

  const handleSubmit = async (e: FormEvent) => {
    e.preventDefault();
    setSaving(true);
    setError(null);

    const payload: UpsertSalvoRequest = {
      id: editingId ?? (salvoId.trim() || `salvo-${Date.now().toString(36)}`),
      name: name.trim(),
      description: description.trim() || null,
      entries: entries.map((entry) => ({
        deviceId: entry.deviceId.trim(),
        destinationIndex: Number(entry.destinationIndex),
        sourceIndex: Number(entry.sourceIndex),
        level: entry.level.trim() || 'Video',
      })),
    };

    try {
      await onSave(editingId, payload);
      resetForm();
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setSaving(false);
    }
  };

  const handleExecute = async (id: string) => {
    setExecutingId(id);
    setError(null);
    try {
      const result = await onExecute(id);
      setLastResult(result);
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setExecutingId(null);
    }
  };

  const handleDelete = async (id: string) => {
    setError(null);
    try {
      await onDelete(id);
      if (editingId === id) {
        resetForm();
      }
      if (lastResult?.salvoId === id) {
        setLastResult(null);
      }
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    }
  };

  return (
    <section className="panel">
      <div className="panel-header">
        <div>
          <h2>Routing Salvos (Macros)</h2>
          <p className="panel-subtitle">
            One-click multi-crosspoint presets persisted in SQLite ({salvos.length})
          </p>
        </div>
        {selectedDevice?.capabilities.includes('RouterControl') && selectedCrosspoints.length > 0 && (
          <button
            type="button"
            className="btn btn-secondary btn-sm"
            onClick={handleCaptureSelectedRoutes}
          >
            Add current selected routes
          </button>
        )}
      </div>

      {error && <p className="inline-error">{error}</p>}

      {lastResult && (
        <div className={`salvo-result-banner ${lastResult.allSucceeded ? 'badge-connected' : 'badge-warning'}`}>
          <strong>{lastResult.salvoName}:</strong> {lastResult.succeededCount}/{lastResult.results.length} succeeded
          {lastResult.failedCount > 0 && (
            <div className="mono">
              {lastResult.results
                .filter((r) => !r.succeeded)
                .map((r) => `${r.deviceId} OUT ${r.destinationIndex + 1}: ${r.error ?? 'Failed'}`)
                .join(' • ')}
            </div>
          )}
        </div>
      )}

      <div className="modal-grid">
        <div className="modal-section">
          <h3>Saved Salvos</h3>
          {salvos.length === 0 ? (
            <p className="empty-state">No salvos saved yet.</p>
          ) : (
            <ul className="salvo-list">
              {salvos.map((salvo) => (
                <li key={salvo.id} className={`salvo-item ${editingId === salvo.id ? 'selected' : ''}`}>
                  <div>
                    <div className="device-item-top">
                      <strong>{salvo.name}</strong>
                      <span className="tag mono">{salvo.entries.length} route{salvo.entries.length === 1 ? '' : 's'}</span>
                    </div>
                    {salvo.description && <p className="panel-subtitle">{salvo.description}</p>}
                  </div>
                  <div className="config-actions">
                    <button
                      type="button"
                      className="btn btn-primary btn-sm"
                      disabled={executingId === salvo.id}
                      onClick={() => void handleExecute(salvo.id)}
                    >
                      {executingId === salvo.id ? 'Running…' : 'Execute'}
                    </button>
                    <button
                      type="button"
                      className="btn btn-secondary btn-sm"
                      onClick={() => handleEdit(salvo)}
                    >
                      Edit
                    </button>
                    <button
                      type="button"
                      className="btn btn-secondary btn-sm"
                      onClick={() => void handleDelete(salvo.id)}
                    >
                      Delete
                    </button>
                  </div>
                </li>
              ))}
            </ul>
          )}
        </div>

        <form className="modal-section device-form" onSubmit={(e) => void handleSubmit(e)}>
          <h3>{editingId ? `Edit Salvo: ${editingId}` : 'New Salvo'}</h3>

          <div className="form-row">
            <label>
              ID
              <input
                disabled={editingId !== null}
                value={salvoId}
                onChange={(e) => setSalvoId(e.target.value)}
                placeholder="salvo-news-open"
              />
            </label>
            <label>
              Name
              <input
                required
                value={name}
                onChange={(e) => setName(e.target.value)}
                placeholder="News Open"
              />
            </label>
          </div>

          <label>
            Description (optional)
            <input
              value={description}
              onChange={(e) => setDescription(e.target.value)}
              placeholder="Switches PGM, PVW and AUX lines"
            />
          </label>

          <div className="salvo-entries">
            {entries.map((entry, idx) => (
              <div key={idx} className="salvo-entry-row">
                <select
                  aria-label={`Entry ${idx + 1} device`}
                  value={entry.deviceId}
                  onChange={(e) => updateEntry(idx, { deviceId: e.target.value })}
                  required
                >
                  <option value="">Router…</option>
                  {routerDevices.map((dev) => (
                    <option key={dev.id} value={dev.id}>
                      {dev.name}
                    </option>
                  ))}
                  {entry.deviceId && !routerDevices.some((d) => d.id === entry.deviceId) && (
                    <option value={entry.deviceId}>{entry.deviceId}</option>
                  )}
                </select>
                <input
                  type="number"
                  min={0}
                  aria-label={`Entry ${idx + 1} destination`}
                  title="Destination index (0-based)"
                  value={entry.destinationIndex}
                  onChange={(e) => updateEntry(idx, { destinationIndex: Number(e.target.value) })}
                  placeholder="Dest"
                />
                <input
                  type="number"
                  min={0}
                  aria-label={`Entry ${idx + 1} source`}
                  title="Source index (0-based)"
                  value={entry.sourceIndex}
                  onChange={(e) => updateEntry(idx, { sourceIndex: Number(e.target.value) })}
                  placeholder="Src"
                />
                <input
                  type="text"
                  aria-label={`Entry ${idx + 1} level`}
                  value={entry.level}
                  onChange={(e) => updateEntry(idx, { level: e.target.value })}
                  placeholder="Video"
                />
                <button
                  type="button"
                  className="btn btn-secondary btn-sm"
                  disabled={entries.length <= 1}
                  onClick={() => setEntries((prev) => prev.filter((_, i) => i !== idx))}
                >
                  ×
                </button>
              </div>
            ))}
          </div>

          <div className="config-actions">
            <button
              type="button"
              className="btn btn-secondary btn-sm"
              onClick={() => setEntries((prev) => [...prev, createEmptyEntry(defaultDeviceId)])}
            >
              + Add Route
            </button>
            <button type="submit" className="btn btn-primary btn-sm" disabled={saving}>
              {saving ? 'Saving…' : editingId ? 'Update Salvo' : 'Save Salvo'}
            </button>
            {editingId && (
              <button type="button" className="btn btn-secondary btn-sm" onClick={resetForm}>
                Cancel
              </button>
            )}
          </div>
        </form>
      </div>
    </section>
  );
}
