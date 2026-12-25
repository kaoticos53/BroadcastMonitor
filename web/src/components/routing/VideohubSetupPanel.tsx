import { useEffect, useMemo, useRef, useState } from 'react';
import { apiClient } from '../../services/apiClient';
import type {
  AuthStatus,
  DeviceSummary,
  PortHardwareStatus,
  RouterConfigurationSnapshot,
  RouterLockOwnership,
  RouterPort,
  RouterPortDirection,
  RouterSnapshot,
  RouterSnapshotDiff,
  SerialPortDirection,
  SetPortLabelRequest,
  SetSerialDirectionRequest,
  SetTakeModeRequest,
} from '../../types/broadcast';

interface VideohubSetupPanelProps {
  device: DeviceSummary;
  config: RouterConfigurationSnapshot | null;
  ports: RouterPort[];
  authStatus: AuthStatus | null;
  onSetPortLabel: (payload: SetPortLabelRequest) => Promise<void>;
  onSetTakeMode: (payload: SetTakeModeRequest) => Promise<void>;
  onSetSerialDirection: (payload: SetSerialDirectionRequest) => Promise<void>;
  onSetOutputLock: (
    destinationIndex: number,
    isLocked: boolean,
    level: string,
    forceUnlock?: boolean,
  ) => Promise<void>;
  onRefreshConfig: () => Promise<void>;
  onSnapshotRestored?: () => Promise<void>;
}

type SetupTab = 'chassis' | 'labels' | 'locks' | 'advanced' | 'snapshots';
type LabelSectionKey = 'input-video' | 'output-video' | 'output-monitoring' | 'output-serial';

function inferRackUnits(modelName?: string | null): string {
  const m = (modelName ?? '').toLowerCase();
  if (m.includes('mini 4x2') || m.includes('mini 4×2')) return '⅓ RU';
  if (m.includes('mini 6x2') || m.includes('mini 6×2')) return '½ RU';
  if (m.includes('mini 8x4') || m.includes('mini 8×4')) return '⅔ RU';
  if (m.includes('universal') && m.includes('72')) return '5 RU';
  if (m.includes('80x80') || m.includes('120x120')) return '4 RU';
  if (m.includes('40x40')) return '2 RU';
  return '1 RU';
}

function hasDualPsu(modelName?: string | null): boolean {
  const m = (modelName ?? '').toLowerCase();
  return m.includes('40x40') || m.includes('80x80') || m.includes('120x120') || m.includes('universal');
}

function hasCleanSwitch(modelName?: string | null): boolean {
  const m = (modelName ?? '').toLowerCase();
  return m.includes('cleanswitch') || m.includes('mini 4x2') || m.includes('mini 8x4');
}

function hasRedundantRef(modelName?: string | null): boolean {
  return (modelName ?? '').toLowerCase().includes('80x80');
}

function statusBadgeClass(status: PortHardwareStatus): string {
  switch (status) {
    case 'Bnc':
      return 'vh-status-bnc';
    case 'Optical':
      return 'vh-status-optical';
    case 'None':
      return 'vh-status-none';
    default:
      return 'vh-status-unknown';
  }
}

function lockOwnershipBadge(ownership?: RouterLockOwnership, isLocked?: boolean): {
  label: string;
  className: string;
} {
  const effective: RouterLockOwnership =
    ownership ?? (isLocked ? 'LockedByOther' : 'Unlocked');
  if (effective === 'Owned') {
    return { label: 'Owned (O)', className: 'vh-lock-owned' };
  }
  if (effective === 'LockedByOther') {
    return { label: 'Locked (L)', className: 'vh-lock-other' };
  }
  return { label: 'Unlocked (U)', className: 'vh-lock-unlocked' };
}

function sectionMeta(key: LabelSectionKey): { direction: RouterPortDirection; level: string; label: string } {
  switch (key) {
    case 'input-video':
      return { direction: 'Input', level: 'Video', label: 'Video Inputs' };
    case 'output-video':
      return { direction: 'Output', level: 'Video', label: 'Video Outputs' };
    case 'output-monitoring':
      return { direction: 'Output', level: 'Monitoring', label: 'Monitoring Outputs' };
    case 'output-serial':
      return { direction: 'Output', level: 'Serial', label: 'Serial Ports' };
  }
}

function escapeCsvCell(value: string): string {
  if (/[",\n\r]/.test(value)) {
    return `"${value.replace(/"/g, '""')}"`;
  }
  return value;
}

function parseCsvLine(line: string): string[] {
  const result: string[] = [];
  let current = '';
  let inQuotes = false;
  for (let i = 0; i < line.length; i++) {
    const ch = line[i];
    if (inQuotes) {
      if (ch === '"' && line[i + 1] === '"') {
        current += '"';
        i++;
      } else if (ch === '"') {
        inQuotes = false;
      } else {
        current += ch;
      }
    } else if (ch === '"') {
      inQuotes = true;
    } else if (ch === ',') {
      result.push(current);
      current = '';
    } else {
      current += ch;
    }
  }
  result.push(current);
  return result;
}

export function VideohubSetupPanel({
  device,
  config,
  ports,
  authStatus,
  onSetPortLabel,
  onSetTakeMode,
  onSetSerialDirection,
  onSetOutputLock,
  onRefreshConfig,
  onSnapshotRestored,
}: VideohubSetupPanelProps) {
  const [tab, setTab] = useState<SetupTab>('chassis');
  const [labelSection, setLabelSection] = useState<LabelSectionKey>('input-video');
  const [labelFilter, setLabelFilter] = useState('');
  const [labelDrafts, setLabelDrafts] = useState<Record<string, string>>({});
  const [lockLevel, setLockLevel] = useState<'Video' | 'Monitoring' | 'Serial'>('Video');
  const [busyKey, setBusyKey] = useState<string | null>(null);
  const [feedback, setFeedback] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [outputTakeIdx, setOutputTakeIdx] = useState<number>(0);
  const [snapshots, setSnapshots] = useState<RouterSnapshot[]>([]);
  const [snapName, setSnapName] = useState('');
  const [snapDesc, setSnapDesc] = useState('');
  const [activeDiff, setActiveDiff] = useState<RouterSnapshotDiff | null>(null);
  const [restoreScope, setRestoreScope] = useState<Record<string, boolean>>({
    Labels: true,
    Crosspoints: true,
    Locks: true,
    TakeMode: true,
    SerialDirections: true,
  });
  const [restoreForceUnlock, setRestoreForceUnlock] = useState(false);
  const fileInputRef = useRef<HTMLInputElement | null>(null);

  const authActive = Boolean(authStatus?.authEnabled);
  const isOperatorOrAdmin = !authActive || authStatus?.role === 'Operator' || authStatus?.role === 'Admin';
  const isAdmin = !authActive || authStatus?.role === 'Admin';

  useEffect(() => {
    setLabelDrafts({});
    setFeedback(null);
    setError(null);
  }, [device.id, labelSection]);

  useEffect(() => {
    if (tab !== 'snapshots') return;
    void apiClient
      .getRouterSnapshots(device.id)
      .then(setSnapshots)
      .catch((err: unknown) => setError(err instanceof Error ? err.message : String(err)));
  }, [device.id, tab]);

  const loadSnapshots = async () => {
    try {
      setSnapshots(await apiClient.getRouterSnapshots(device.id));
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    }
  };

  const handleCaptureSnapshot = async () => {
    if (!isAdmin || !snapName.trim()) return;
    setBusyKey('snap:capture');
    setError(null);
    setFeedback(null);
    try {
      const created = await apiClient.captureRouterSnapshot(device.id, {
        name: snapName.trim(),
        description: snapDesc.trim() || null,
      });
      setSnapName('');
      setSnapDesc('');
      setFeedback(`Captured snapshot "${created.name}".`);
      await loadSnapshots();
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusyKey(null);
    }
  };

  const handleDiffSnapshot = async (snapshotId: string) => {
    setBusyKey(`snap:diff:${snapshotId}`);
    setError(null);
    try {
      setActiveDiff(await apiClient.diffRouterSnapshot(device.id, snapshotId));
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusyKey(null);
    }
  };

  const handleRestoreSnapshot = async (snapshotId: string) => {
    if (!isAdmin) return;
    const selected = Object.entries(restoreScope)
      .filter(([, checked]) => checked)
      .map(([name]) => name);
    const scopeStr = selected.length > 0 ? selected.join(', ') : 'None';
    setBusyKey(`snap:restore:${snapshotId}`);
    setError(null);
    setFeedback(null);
    try {
      const res = await apiClient.restoreRouterSnapshot(device.id, snapshotId, {
        scope: scopeStr,
        forceUnlock: restoreForceUnlock,
      });
      setFeedback(
        `Restore (${res.scope}): ${res.appliedCount} applied, ${res.failedCount} failed.`,
      );
      if (onSnapshotRestored) await onSnapshotRestored();
      await handleDiffSnapshot(snapshotId);
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusyKey(null);
    }
  };

  const handleDeleteSnapshot = async (snapshotId: string) => {
    if (!isAdmin) return;
    setBusyKey(`snap:del:${snapshotId}`);
    setError(null);
    try {
      await apiClient.deleteRouterSnapshot(device.id, snapshotId);
      if (activeDiff?.snapshotId === snapshotId) setActiveDiff(null);
      await loadSnapshots();
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusyKey(null);
    }
  };

  const activeSection = sectionMeta(labelSection);
  const sectionPorts = useMemo(() => {
    const q = labelFilter.trim().toLowerCase();
    return ports
      .filter(
        (p) =>
          p.direction === activeSection.direction &&
          (p.level ?? 'Video').toLowerCase() === activeSection.level.toLowerCase(),
      )
      .sort((a, b) => a.index - b.index)
      .filter(
        (p) =>
          !q ||
          p.label.toLowerCase().includes(q) ||
          String(p.index + 1).includes(q),
      );
  }, [ports, activeSection.direction, activeSection.level, labelFilter]);

  const lockPorts = useMemo(
    () =>
      ports
        .filter(
          (p) =>
            p.direction === 'Output' &&
            (p.level ?? 'Video').toLowerCase() === lockLevel.toLowerCase(),
        )
        .sort((a, b) => a.index - b.index),
    [ports, lockLevel],
  );

  const serialIndices = useMemo(() => {
    const set = new Set<number>();
    if (config) {
      for (const key of Object.keys(config.serialPortDirections)) {
        const idx = Number(key);
        if (Number.isInteger(idx)) set.add(idx);
      }
    }
    for (const p of ports) {
      if ((p.level ?? '').toLowerCase() === 'serial') set.add(p.index);
    }
    return Array.from(set).sort((a, b) => a - b);
  }, [config, ports]);

  const inputStatuses = useMemo(
    () =>
      Object.entries(config?.videoInputStatuses ?? {})
        .map(([k, v]) => [Number(k), v] as const)
        .sort((a, b) => a[0] - b[0]),
    [config],
  );

  const outputStatuses = useMemo(
    () =>
      Object.entries(config?.videoOutputStatuses ?? {})
        .map(([k, v]) => [Number(k), v] as const)
        .sort((a, b) => a[0] - b[0]),
    [config],
  );

  const getLockMap = (level: 'Video' | 'Monitoring' | 'Serial'): Record<string, RouterLockOwnership> => {
    if (!config) return {};
    if (level === 'Monitoring') return config.monitoringOutputLocks;
    if (level === 'Serial') return config.serialPortLocks;
    return config.videoOutputLocks;
  };

  const handleSaveLabel = async (port: RouterPort) => {
    const key = `${activeSection.direction}:${activeSection.level}:${port.index}`;
    const nextLabel = (labelDrafts[key] ?? port.label).trim();
    if (!nextLabel || nextLabel.includes('\n') || nextLabel.includes('\r')) {
      setError('Label cannot be empty or contain line breaks.');
      return;
    }
    setBusyKey(key);
    setError(null);
    setFeedback(null);
    try {
      await onSetPortLabel({
        direction: activeSection.direction,
        level: activeSection.level,
        index: port.index,
        label: nextLabel,
      });
      setFeedback(`Updated ${activeSection.level} ${activeSection.direction} ${port.index + 1} → "${nextLabel}".`);
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusyKey(null);
    }
  };

  const handleExportCsv = () => {
    const header = 'direction,level,index,label';
    const rows = ports
      .slice()
      .sort((a, b) => {
        const dirCmp = a.direction.localeCompare(b.direction);
        if (dirCmp !== 0) return dirCmp;
        const lvlCmp = (a.level ?? 'Video').localeCompare(b.level ?? 'Video');
        if (lvlCmp !== 0) return lvlCmp;
        return a.index - b.index;
      })
      .map((p) =>
        [p.direction, p.level ?? 'Video', String(p.index), escapeCsvCell(p.label)].join(','),
      );
    const blob = new Blob([[header, ...rows].join('\n')], { type: 'text/csv;charset=utf-8' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = `${device.id}-videohub-labels.csv`;
    a.click();
    URL.revokeObjectURL(url);
  };

  const handleImportCsv = async (file: File) => {
    setError(null);
    setFeedback(null);
    setBusyKey('csv-import');
    let applied = 0;
    let failed = 0;
    try {
      const text = await file.text();
      const lines = text.split(/\r?\n/).map((l) => l.trim()).filter(Boolean);
      for (let i = 0; i < lines.length; i++) {
        if (i === 0 && lines[i].toLowerCase().startsWith('direction,')) continue;
        const cols = parseCsvLine(lines[i]);
        if (cols.length < 4) {
          failed++;
          continue;
        }
        const [dirRaw, levelRaw, idxRaw, labelRaw] = cols;
        const direction: RouterPortDirection =
          dirRaw.trim().toLowerCase() === 'input' ? 'Input' : 'Output';
        const index = Number(idxRaw);
        const label = labelRaw.trim();
        if (!Number.isInteger(index) || index < 0 || !label) {
          failed++;
          continue;
        }
        try {
          await onSetPortLabel({
            direction,
            level: levelRaw.trim() || 'Video',
            index,
            label,
          });
          applied++;
        } catch {
          failed++;
        }
      }
      setFeedback(`CSV import finished: ${applied} applied${failed > 0 ? `, ${failed} failed` : ''}.`);
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusyKey(null);
      if (fileInputRef.current) fileInputRef.current.value = '';
    }
  };

  const handleToggleLock = async (index: number, isLocked: boolean, forceUnlock = false) => {
    const key = `lock:${lockLevel}:${index}`;
    setBusyKey(key);
    setError(null);
    setFeedback(null);
    try {
      await onSetOutputLock(index, isLocked, lockLevel, forceUnlock);
      setFeedback(
        forceUnlock
          ? `Force unlocked ${lockLevel} output ${index + 1}.`
          : `${isLocked ? 'Locked' : 'Unlocked'} ${lockLevel} output ${index + 1}.`,
      );
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusyKey(null);
    }
  };

  const handleTakeMode = async (enabled: boolean, outputIndex?: number | null) => {
    const key = outputIndex !== undefined && outputIndex !== null ? `take:${outputIndex}` : 'take:global';
    setBusyKey(key);
    setError(null);
    setFeedback(null);
    try {
      await onSetTakeMode({ enabled, outputIndex: outputIndex ?? null });
      setFeedback(
        outputIndex !== undefined && outputIndex !== null
          ? `Output ${outputIndex + 1} Take Mode → ${enabled ? 'Enabled' : 'Disabled'}.`
          : `Global Take Mode → ${enabled ? 'Enabled' : 'Disabled'}.`,
      );
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusyKey(null);
    }
  };

  const handleSerialDirection = async (portIndex: number, direction: SerialPortDirection) => {
    const key = `serial:${portIndex}`;
    setBusyKey(key);
    setError(null);
    setFeedback(null);
    try {
      await onSetSerialDirection({ portIndex, direction });
      setFeedback(`RS-422 port ${portIndex + 1} direction → ${direction}.`);
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusyKey(null);
    }
  };

  const modelName = config?.modelName ?? device.name;

  return (
    <section id="videohub-setup-panel" className="panel vh-setup-panel">
      <div className="panel-header">
        <div>
          <h2>Videohub Internal Setup</h2>
          <p className="panel-subtitle">
            {modelName} — Protocol v{config?.protocolVersion ?? '2.8'} (IRouterConfigurationControl)
          </p>
        </div>

        <div className="alarm-controls">
          <div className="level-tabs" role="tablist" aria-label="Videohub setup tabs">
            <button
              type="button"
              role="tab"
              aria-selected={tab === 'chassis'}
              className={`btn btn-sm ${tab === 'chassis' ? 'btn-primary' : 'btn-secondary'}`}
              onClick={() => setTab('chassis')}
            >
              Chassis &amp; Status
            </button>
            <button
              type="button"
              role="tab"
              aria-selected={tab === 'labels'}
              className={`btn btn-sm ${tab === 'labels' ? 'btn-primary' : 'btn-secondary'}`}
              onClick={() => setTab('labels')}
            >
              Labels (Live + CSV)
            </button>
            <button
              type="button"
              role="tab"
              aria-selected={tab === 'locks'}
              className={`btn btn-sm ${tab === 'locks' ? 'btn-primary' : 'btn-secondary'}`}
              onClick={() => setTab('locks')}
            >
              Locks &amp; Force
            </button>
            <button
              type="button"
              role="tab"
              aria-selected={tab === 'advanced'}
              className={`btn btn-sm ${tab === 'advanced' ? 'btn-primary' : 'btn-secondary'}`}
              onClick={() => setTab('advanced')}
            >
              Take Mode &amp; RS-422
            </button>
            <button
              type="button"
              role="tab"
              aria-selected={tab === 'snapshots'}
              className={`btn btn-sm ${tab === 'snapshots' ? 'btn-primary' : 'btn-secondary'}`}
              onClick={() => setTab('snapshots')}
            >
              Snapshots &amp; Drift
            </button>
          </div>
          <button
            type="button"
            className="btn btn-secondary btn-sm"
            onClick={() => void onRefreshConfig()}
          >
            Refresh
          </button>
        </div>
      </div>

      {error && <p className="inline-error">{error}</p>}
      {feedback && <p className="vh-feedback">{feedback}</p>}

      {!config ? (
        <p className="empty-state">Waiting for Videohub configuration snapshot…</p>
      ) : tab === 'chassis' ? (
        <div className="vh-chassis-grid">
          <div className="vh-meta-cards">
            <div className="vh-meta-card">
              <span className="muted">Form Factor</span>
              <strong className="mono">{inferRackUnits(modelName)}</strong>
            </div>
            <div className="vh-meta-card">
              <span className="muted">Model Name</span>
              <strong>{config.modelName ?? '—'}</strong>
            </div>
            <div className="vh-meta-card">
              <span className="muted">Friendly Name</span>
              <strong>{config.friendlyName ?? '—'}</strong>
            </div>
            <div className="vh-meta-card">
              <span className="muted">Protocol Version</span>
              <strong className="mono">{config.protocolVersion ?? '—'}</strong>
            </div>
            <div className="vh-meta-card">
              <span className="muted">Initial Dump</span>
              <strong className={config.initialDumpCompleted ? 'vh-ok-text' : 'muted'}>
                {config.initialDumpCompleted ? 'Complete (END PRELUDE)' : 'Pending'}
              </strong>
            </div>
          </div>

          <div className="vh-badge-row">
            <span className={`badge ${config.takeMode ? 'badge-warning' : 'badge-connected'}`}>
              Take Mode: {config.takeMode ? 'ON' : 'OFF'}
            </span>
            {hasDualPsu(modelName) && <span className="badge badge-connected">Dual AC PSU</span>}
            {hasCleanSwitch(modelName) && <span className="badge badge-connected">CleanSwitch</span>}
            {hasRedundantRef(modelName) && <span className="badge badge-connected">Ref Redundant</span>}
          </div>

          <div className="vh-status-sections">
            <div>
              <h4>Video Input Status ({inputStatuses.length})</h4>
              {inputStatuses.length === 0 ? (
                <p className="muted">No input status reported.</p>
              ) : (
                <div className="vh-port-chips">
                  {inputStatuses.map(([idx, st]) => (
                    <span key={`in-${idx}`} className={`vh-port-chip ${statusBadgeClass(st)}`}>
                      IN {idx + 1}: {st}
                    </span>
                  ))}
                </div>
              )}
            </div>
            <div>
              <h4>Video Output Status ({outputStatuses.length})</h4>
              {outputStatuses.length === 0 ? (
                <p className="muted">No output status reported.</p>
              ) : (
                <div className="vh-port-chips">
                  {outputStatuses.map(([idx, st]) => (
                    <span key={`out-${idx}`} className={`vh-port-chip ${statusBadgeClass(st)}`}>
                      OUT {idx + 1}: {st}
                    </span>
                  ))}
                </div>
              )}
            </div>
            {serialIndices.length > 0 && (
              <div>
                <h4>RS-422 Serial Ports (DB9) ({serialIndices.length})</h4>
                <div className="vh-port-chips">
                  {serialIndices.map((idx) => (
                    <span
                      key={`ser-${idx}`}
                      className="vh-port-chip port-hw-db9"
                      title="D-Sub 9-pin (DB9) Serial"
                    >
                      Serial {idx + 1}: DB9 · {config.serialPortDirections[String(idx)] ?? 'Auto'}
                    </span>
                  ))}
                </div>
              </div>
            )}
          </div>
        </div>
      ) : tab === 'labels' ? (
        <div className="vh-labels-wrap">
          <div className="xy-filters">
            <select
              className="inline-select"
              value={labelSection}
              onChange={(e) => setLabelSection(e.target.value as LabelSectionKey)}
              aria-label="Label section"
            >
              <option value="input-video">Video Inputs</option>
              <option value="output-video">Video Outputs</option>
              <option value="output-monitoring">Monitoring Outputs</option>
              <option value="output-serial">Serial Ports</option>
            </select>
            <input
              type="search"
              value={labelFilter}
              onChange={(e) => setLabelFilter(e.target.value)}
              placeholder="Filter ports…"
              aria-label="Filter labels"
            />
            <button type="button" className="btn btn-secondary btn-sm" onClick={handleExportCsv}>
              Export CSV
            </button>
            <button
              type="button"
              className="btn btn-secondary btn-sm"
              disabled={!isOperatorOrAdmin || busyKey === 'csv-import'}
              onClick={() => fileInputRef.current?.click()}
            >
              {busyKey === 'csv-import' ? 'Importing…' : 'Import CSV'}
            </button>
            <input
              ref={fileInputRef}
              type="file"
              accept=".csv,text/csv"
              className="vh-hidden-file"
              onChange={(e) => {
                const file = e.target.files?.[0];
                if (file) void handleImportCsv(file);
              }}
            />
          </div>

          {!isOperatorOrAdmin && (
            <p className="muted">Read-only mode: Operator or Admin role required to edit labels.</p>
          )}

          {sectionPorts.length === 0 ? (
            <p className="empty-state">No ports available for {activeSection.label}.</p>
          ) : (
            <div className="vh-label-grid">
              {sectionPorts.map((port) => {
                const key = `${activeSection.direction}:${activeSection.level}:${port.index}`;
                const value = labelDrafts[key] ?? port.label;
                return (
                  <div key={key} className="vh-label-row">
                    <span className="mono muted vh-label-idx">#{port.index + 1}</span>
                    <input
                      type="text"
                      value={value}
                      disabled={!isOperatorOrAdmin}
                      onChange={(e) =>
                        setLabelDrafts((prev) => ({ ...prev, [key]: e.target.value }))
                      }
                      onKeyDown={(e) => {
                        if (e.key === 'Enter' && isOperatorOrAdmin) {
                          void handleSaveLabel(port);
                        }
                      }}
                    />
                    <button
                      type="button"
                      className="btn btn-primary btn-sm"
                      disabled={!isOperatorOrAdmin || busyKey === key || value.trim() === port.label}
                      onClick={() => void handleSaveLabel(port)}
                    >
                      {busyKey === key ? '…' : 'Save'}
                    </button>
                  </div>
                );
              })}
            </div>
          )}
        </div>
      ) : tab === 'locks' ? (
        <div className="vh-locks-wrap">
          <div className="xy-filters">
            {(['Video', 'Monitoring', 'Serial'] as const).map((lvl) => (
              <button
                key={lvl}
                type="button"
                className={`btn btn-sm ${lockLevel === lvl ? 'btn-primary' : 'btn-secondary'}`}
                onClick={() => setLockLevel(lvl)}
              >
                {lvl}
              </button>
            ))}
          </div>
          {lockPorts.length === 0 ? (
            <p className="empty-state">No outputs reported on level {lockLevel}.</p>
          ) : (
            <div className="table-wrap">
              <table>
                <thead>
                  <tr>
                    <th>Output</th>
                    <th>Ownership</th>
                    <th>Actions</th>
                  </tr>
                </thead>
                <tbody>
                  {lockPorts.map((port) => {
                    const lockMap = getLockMap(lockLevel);
                    const ownership = lockMap[String(port.index)] ?? port.lockOwnership;
                    const badge = lockOwnershipBadge(ownership, port.isLocked);
                    const locked = badge.className !== 'vh-lock-unlocked';
                    const key = `lock:${lockLevel}:${port.index}`;
                    return (
                      <tr key={port.index}>
                        <td>
                          <span className="mono muted">{port.index + 1}:</span> {port.label}
                        </td>
                        <td>
                          <span className={`vh-lock-badge ${badge.className}`}>{badge.label}</span>
                        </td>
                        <td className="vh-lock-actions">
                          <button
                            type="button"
                            className="btn btn-secondary btn-sm"
                            disabled={!isOperatorOrAdmin || busyKey === key || ownership === 'LockedByOther'}
                            onClick={() => void handleToggleLock(port.index, !locked, false)}
                          >
                            {locked ? 'Unlock (U)' : 'Lock (O)'}
                          </button>
                          {isAdmin && ownership === 'LockedByOther' && (
                            <button
                              type="button"
                              className="btn btn-sm badge-critical"
                              disabled={busyKey === key}
                              onClick={() => void handleToggleLock(port.index, false, true)}
                            >
                              Force Unlock (F)
                            </button>
                          )}
                        </td>
                      </tr>
                    );
                  })}
                </tbody>
              </table>
            </div>
          )}
        </div>
      ) : tab === 'advanced' ? (
        <div className="vh-advanced-grid">
          {!isAdmin && (
            <p className="muted">Admin role is required to change Take Mode or RS-422 port directions.</p>
          )}

          <div className="vh-adv-card">
            <h3>Take Mode</h3>
            <div className="vh-badge-row">
              <button
                type="button"
                className={`btn btn-sm ${config.takeMode ? 'btn-primary' : 'btn-secondary'}`}
                disabled={!isAdmin || busyKey === 'take:global'}
                onClick={() => void handleTakeMode(!config.takeMode, null)}
              >
                Global Take Mode: {config.takeMode ? 'ON' : 'OFF'}
              </button>
            </div>
            <div className="vh-take-override">
              <label className="muted">Output override:</label>
              <input
                type="number"
                min={0}
                value={outputTakeIdx}
                onChange={(e) => setOutputTakeIdx(Math.max(0, Number(e.target.value) || 0))}
                className="vh-num-input"
                disabled={!isAdmin}
              />
              <button
                type="button"
                className="btn btn-secondary btn-sm"
                disabled={!isAdmin || busyKey === `take:${outputTakeIdx}`}
                onClick={() => void handleTakeMode(true, outputTakeIdx)}
              >
                Enable
              </button>
              <button
                type="button"
                className="btn btn-secondary btn-sm"
                disabled={!isAdmin || busyKey === `take:${outputTakeIdx}`}
                onClick={() => void handleTakeMode(false, outputTakeIdx)}
              >
                Disable
              </button>
            </div>
            {Object.keys(config.outputTakeModes).length > 0 && (
              <div className="vh-port-chips">
                {Object.entries(config.outputTakeModes)
                  .sort((a, b) => Number(a[0]) - Number(b[0]))
                  .map(([idx, enabled]) => (
                    <span key={idx} className={`vh-port-chip ${enabled ? 'vh-status-bnc' : 'vh-status-none'}`}>
                      OUT {Number(idx) + 1}: {enabled ? 'ON' : 'OFF'}
                    </span>
                  ))}
              </div>
            )}
          </div>

          <div className="vh-adv-card">
            <h3>RS-422 Serial Port Directions (DB9 D-Sub)</h3>
            {serialIndices.length === 0 ? (
              <p className="muted">No serial ports reported by this router.</p>
            ) : (
              <div className="vh-serial-list">
                {serialIndices.map((idx) => {
                  const dir = config.serialPortDirections[String(idx)] ?? 'Auto';
                  return (
                    <div key={idx} className="vh-serial-row">
                      <span className="mono">
                        Serial {idx + 1}{' '}
                        <span className="port-hw-pill port-hw-db9" title="D-Sub 9-pin (DB9) Serial">
                          DB9
                        </span>
                      </span>
                      <select
                        className="inline-select"
                        value={dir}
                        disabled={!isAdmin || busyKey === `serial:${idx}`}
                        onChange={(e) =>
                          void handleSerialDirection(idx, e.target.value as SerialPortDirection)
                        }
                      >
                        <option value="Control">Control</option>
                        <option value="Slave">Slave</option>
                        <option value="Auto">Auto</option>
                      </select>
                    </div>
                  );
                })}
              </div>
            )}
          </div>
        </div>
      ) : null}

      {config && tab === 'snapshots' && (
        <div className="vh-chassis-grid">
          {isAdmin ? (
            <div className="xy-filters">
              <input
                type="text"
                value={snapName}
                placeholder="Snapshot name (e.g. Pre-Show)"
                onChange={(e) => setSnapName(e.target.value)}
              />
              <input
                type="text"
                value={snapDesc}
                placeholder="Optional description"
                onChange={(e) => setSnapDesc(e.target.value)}
              />
              <button
                type="button"
                className="btn btn-primary btn-sm"
                disabled={!snapName.trim() || busyKey === 'snap:capture'}
                onClick={() => void handleCaptureSnapshot()}
              >
                {busyKey === 'snap:capture' ? 'Capturing…' : 'Capture Snapshot'}
              </button>
            </div>
          ) : (
            <p className="muted">Read-only mode: Admin role required to capture, restore, or delete snapshots.</p>
          )}

          {isAdmin && (
            <div className="vh-badge-row">
              <span className="muted">Restore scope:</span>
              {Object.keys(restoreScope).map((key) => (
                <label key={key} className="auto-checkbox">
                  <input
                    type="checkbox"
                    checked={restoreScope[key]}
                    onChange={(e) =>
                      setRestoreScope((prev) => ({ ...prev, [key]: e.target.checked }))
                    }
                  />
                  {key}
                </label>
              ))}
              <label className="auto-checkbox">
                <input
                  type="checkbox"
                  checked={restoreForceUnlock}
                  onChange={(e) => setRestoreForceUnlock(e.target.checked)}
                />
                Force Unlock
              </label>
            </div>
          )}

          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>Snapshot</th>
                  <th>Captured</th>
                  <th>Size</th>
                  <th>Actions</th>
                </tr>
              </thead>
              <tbody>
                {snapshots.length === 0 ? (
                  <tr>
                    <td colSpan={4} className="muted">No snapshots captured yet.</td>
                  </tr>
                ) : (
                  snapshots.map((snap) => (
                    <tr key={snap.id}>
                      <td>
                        <strong>{snap.name}</strong>
                        {snap.description && <div className="muted">{snap.description}</div>}
                      </td>
                      <td className="mono">{new Date(snap.capturedAt).toLocaleString()}</td>
                      <td className="mono">
                        {snap.ports.length}p / {snap.crosspoints.length}x
                      </td>
                      <td className="vh-lock-actions">
                        <button
                          type="button"
                          className="btn btn-secondary btn-sm"
                          disabled={busyKey === `snap:diff:${snap.id}`}
                          onClick={() => void handleDiffSnapshot(snap.id)}
                        >
                          Compare (Drift)
                        </button>
                        {isAdmin && (
                          <>
                            <button
                              type="button"
                              className="btn btn-primary btn-sm"
                              disabled={busyKey === `snap:restore:${snap.id}`}
                              onClick={() => void handleRestoreSnapshot(snap.id)}
                            >
                              Restore Selected
                            </button>
                            <button
                              type="button"
                              className="btn btn-danger btn-sm"
                              disabled={busyKey === `snap:del:${snap.id}`}
                              onClick={() => void handleDeleteSnapshot(snap.id)}
                            >
                              Delete
                            </button>
                          </>
                        )}
                      </td>
                    </tr>
                  ))
                )}
              </tbody>
            </table>
          </div>

          {activeDiff && (
            <div className="vh-adv-card">
              <div className="vh-badge-row">
                <strong>Drift Report — {activeDiff.snapshotName}</strong>
                <span className={`badge ${activeDiff.hasDrift ? 'badge-warning' : 'badge-connected'}`}>
                  {activeDiff.hasDrift ? `${activeDiff.items.length} differences` : 'No Drift'}
                </span>
              </div>
              {activeDiff.items.length > 0 && (
                <div className="table-wrap">
                  <table>
                    <thead>
                      <tr>
                        <th>Category</th>
                        <th>Key</th>
                        <th>Expected</th>
                        <th>Live</th>
                        <th>Status</th>
                      </tr>
                    </thead>
                    <tbody>
                      {activeDiff.items.map((item, idx) => (
                        <tr key={`${item.category}-${item.key}-${idx}`}>
                          <td>{item.category}</td>
                          <td className="mono">{item.key}</td>
                          <td className="mono">{item.expectedValue ?? '—'}</td>
                          <td className="mono">{item.actualValue ?? '—'}</td>
                          <td>
                            <span
                              className={`badge ${
                                item.changeKind === 'Missing' ? 'badge-critical' : 'badge-warning'
                              }`}
                            >
                              {item.changeKind}
                            </span>
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
            </div>
          )}
        </div>
      )}
    </section>
  );
}
