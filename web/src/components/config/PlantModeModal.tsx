import { useCallback, useEffect, useState } from 'react';
import { apiClient } from '../../services/apiClient';
import type { DeviceOperationMode, SwitchPlantModeResult } from '../../types/broadcast';

export type PlantModeSummary = 'All Simulated' | 'All Real' | 'Hybrid' | 'None';

interface PlantModeModalProps {
  open: boolean;
  currentPlantMode: PlantModeSummary;
  onClose: () => void;
  onApplied: () => Promise<void>;
}

export function PlantModeModal({
  open,
  currentPlantMode,
  onClose,
  onApplied,
}: PlantModeModalProps) {
  const defaultTarget: DeviceOperationMode =
    currentPlantMode === 'All Simulated' ? 'Real' : 'Simulated';
  const [targetMode, setTargetMode] = useState<DeviceOperationMode>(defaultTarget);
  const [preview, setPreview] = useState<SwitchPlantModeResult | null>(null);
  const [loading, setLoading] = useState(false);
  const [applying, setApplying] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [resultSummary, setResultSummary] = useState<string | null>(null);

  const loadPreview = useCallback(async (mode: DeviceOperationMode) => {
    setLoading(true);
    setError(null);
    setResultSummary(null);
    try {
      const data = await apiClient.switchPlantMode({ targetMode: mode, dryRun: true });
      setPreview(data);
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
      setPreview(null);
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    if (!open) return;
    setTargetMode(defaultTarget);
    void loadPreview(defaultTarget);
  }, [open, defaultTarget, loadPreview]);

  if (!open) return null;

  const handleTargetChange = (mode: DeviceOperationMode) => {
    setTargetMode(mode);
    void loadPreview(mode);
  };

  const handleApply = async () => {
    setApplying(true);
    setError(null);
    try {
      const applied = await apiClient.switchPlantMode({ targetMode, dryRun: false });
      const switchedCount = applied.items.filter((i) => i.applied).length;
      const skippedCount = applied.items.filter((i) => !i.applied).length;
      setPreview(applied);
      setResultSummary(`Applied: ${switchedCount} switched, ${skippedCount} skipped.`);
      await onApplied();
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setApplying(false);
    }
  };

  const actionableCount =
    preview?.items.filter((item) => !item.skippedReason).length ?? 0;

  return (
    <div
      className="modal-backdrop"
      role="dialog"
      aria-modal="true"
      aria-label="Global Plant Mode Switcher"
    >
      <div className="modal-card plant-mode-modal">
        <div className="panel-header">
          <div>
            <h2>Plant Mode Switcher</h2>
            <p className="panel-subtitle">
              Current state: <strong>{currentPlantMode}</strong> · Preview changes before applying
            </p>
          </div>
          <button type="button" className="btn btn-secondary btn-sm" onClick={onClose}>
            Close
          </button>
        </div>

        <div className="plant-mode-controls">
          <label>
            Target Mode
            <select
              aria-label="Target Mode"
              value={targetMode}
              disabled={applying}
              onChange={(e) => handleTargetChange(e.target.value as DeviceOperationMode)}
            >
              <option value="Simulated">All Simulated (Protocol Sidecar)</option>
              <option value="Real">All Real Hardware</option>
            </select>
          </label>
          <button
            type="button"
            className="btn btn-secondary btn-sm"
            disabled={loading || applying}
            onClick={() => void loadPreview(targetMode)}
          >
            Refresh Preview
          </button>
        </div>

        {error && <p className="inline-error">{error}</p>}
        {resultSummary && <p className="plant-mode-success">{resultSummary}</p>}

        {loading ? (
          <p className="empty-state">Calculating dry-run preview…</p>
        ) : !preview || preview.items.length === 0 ? (
          <p className="empty-state">No configured devices found.</p>
        ) : (
          <div className="plant-mode-table-wrap">
            <table className="plant-mode-table">
              <thead>
                <tr>
                  <th>Device</th>
                  <th>Driver</th>
                  <th>Transition</th>
                  <th>Target Endpoint</th>
                  <th>Status</th>
                </tr>
              </thead>
              <tbody>
                {preview.items.map((item) => (
                  <tr key={item.deviceId} className={item.skippedReason ? 'row-skipped' : ''}>
                    <td>
                      <strong>{item.name}</strong>
                      <div className="mono muted-xs">{item.deviceId}</div>
                    </td>
                    <td className="mono">{item.driverType}</td>
                    <td className="mono">
                      {item.previousMode} → {item.nextMode}
                    </td>
                    <td className="mono">{item.targetEndpoint ?? '—'}</td>
                    <td>
                      {item.applied ? (
                        <span className="badge badge-connected">Applied</span>
                      ) : item.skippedReason ? (
                        <span className="badge badge-secondary">Skipped: {item.skippedReason}</span>
                      ) : (
                        <span className="badge badge-info">Ready</span>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}

        <div className="config-actions plant-mode-footer">
          <button
            type="button"
            className="btn btn-primary"
            disabled={loading || applying || !preview || (!preview.dryRun && Boolean(resultSummary)) || actionableCount === 0}
            onClick={() => void handleApply()}
          >
            {applying ? 'Applying…' : `Confirm & Apply (${actionableCount})`}
          </button>
          <button type="button" className="btn btn-secondary" onClick={onClose}>
            Cancel
          </button>
        </div>
      </div>
    </div>
  );
}
