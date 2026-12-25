import { useEffect, useRef, useState } from 'react';
import type { PortLabelMode, RouterLockOwnership } from '../../types/broadcast';

export type ContextRole = 'Viewer' | 'Operator' | 'Admin';

export type TopologyContextActionId =
  | 'probe'
  | 'trace'
  | 'rename'
  | 'lock'
  | 'unlock'
  | 'force-unlock'
  | 'toggle-take-mode'
  | 'open-setup'
  | 'open-operations';

export type TopologyContextTarget =
  | {
      kind: 'port';
      deviceId: string;
      deviceName: string;
      portIndex: number;
      portLabel: string;
      direction: 'Input' | 'Output';
      level: string;
      portLabelMode?: PortLabelMode;
      isLocked: boolean;
      lockOwnership?: RouterLockOwnership;
      canConfigureLabels: boolean;
      canLockOutputs: boolean;
    }
  | {
      kind: 'node';
      deviceId: string;
      deviceName: string;
      isVideohubConfigurable: boolean;
      takeMode?: boolean;
    };

export interface TopologyContextMenuAction {
  id: TopologyContextActionId;
  label: string;
  danger?: boolean;
}

export function getVisibleContextActions(
  target: TopologyContextTarget,
  role: ContextRole,
): TopologyContextMenuAction[] {
  const isOpOrAdmin = role === 'Operator' || role === 'Admin';
  const isAdmin = role === 'Admin';

  if (target.kind === 'port') {
    const actions: TopologyContextMenuAction[] = [
      { id: 'probe', label: 'Probe Signal' },
      { id: 'trace', label: 'Trace Port' },
    ];

    if (target.canConfigureLabels && isOpOrAdmin) {
      actions.push({ id: 'rename', label: 'Rename Label…' });
    }

    if (target.direction === 'Output' && target.canLockOutputs) {
      if (!target.isLocked && isOpOrAdmin) {
        actions.push({ id: 'lock', label: 'Lock Output (O)' });
      } else if (target.isLocked && target.lockOwnership !== 'LockedByOther' && isOpOrAdmin) {
        actions.push({ id: 'unlock', label: 'Unlock Output (U)' });
      } else if (target.isLocked && target.lockOwnership === 'LockedByOther' && isAdmin) {
        actions.push({ id: 'force-unlock', label: 'Force Unlock (F)', danger: true });
      }
    }

    return actions;
  }

  const nodeActions: TopologyContextMenuAction[] = [];
  if (target.isVideohubConfigurable && isAdmin) {
    nodeActions.push({
      id: 'toggle-take-mode',
      label: target.takeMode ? 'Take Mode: Turn OFF' : 'Take Mode: Turn ON',
    });
  }
  if (target.isVideohubConfigurable) {
    nodeActions.push({ id: 'open-setup', label: 'Open Internal Setup' });
  }
  nodeActions.push({ id: 'open-operations', label: 'Open Operations' });
  return nodeActions;
}

interface TopologyContextMenuProps {
  x: number;
  y: number;
  target: TopologyContextTarget;
  role: ContextRole;
  onClose: () => void;
  onProbePort: (target: Extract<TopologyContextTarget, { kind: 'port' }>) => Promise<void>;
  onTracePort: (target: Extract<TopologyContextTarget, { kind: 'port' }>) => void;
  onRenameLabel: (
    target: Extract<TopologyContextTarget, { kind: 'port' }>,
    nextLabel: string,
  ) => Promise<void>;
  onConfigurePortLabel?: (
    target: Extract<TopologyContextTarget, { kind: 'port' }>,
    fixedLabel: string | null,
    mode: PortLabelMode,
  ) => Promise<void>;
  onToggleLock: (
    target: Extract<TopologyContextTarget, { kind: 'port' }>,
    isLocked: boolean,
    forceUnlock: boolean,
  ) => Promise<void>;
  onToggleTakeMode: (target: Extract<TopologyContextTarget, { kind: 'node' }>) => Promise<void>;
  onOpenInternalSetup: (deviceId: string) => void;
  onOpenOperations: (deviceId: string) => void;
}

export function TopologyContextMenu({
  x,
  y,
  target,
  role,
  onClose,
  onProbePort,
  onTracePort,
  onRenameLabel,
  onConfigurePortLabel,
  onToggleLock,
  onToggleTakeMode,
  onOpenInternalSetup,
  onOpenOperations,
}: TopologyContextMenuProps) {
  const menuRef = useRef<HTMLDivElement | null>(null);
  const [renaming, setRenaming] = useState(false);
  const [labelDraft, setLabelDraft] = useState(target.kind === 'port' ? target.portLabel : '');
  const [modeDraft, setModeDraft] = useState<PortLabelMode>(
    target.kind === 'port' ? (target.portLabelMode ?? 'Fixed') : 'Fixed',
  );
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    setRenaming(false);
    setLabelDraft(target.kind === 'port' ? target.portLabel : '');
    setModeDraft(target.kind === 'port' ? (target.portLabelMode ?? 'Fixed') : 'Fixed');
    setError(null);
  }, [target]);

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        e.preventDefault();
        onClose();
      }
    };

    const onMouseDown = (e: MouseEvent) => {
      if (menuRef.current && !menuRef.current.contains(e.target as Node)) {
        onClose();
      }
    };

    window.addEventListener('keydown', onKeyDown);
    document.addEventListener('mousedown', onMouseDown);
    return () => {
      window.removeEventListener('keydown', onKeyDown);
      document.removeEventListener('mousedown', onMouseDown);
    };
  }, [onClose]);

  const actions = getVisibleContextActions(target, role);
  const left = Math.max(8, Math.min(x, (typeof window !== 'undefined' ? window.innerWidth : 1280) - 250));
  const top = Math.max(8, Math.min(y, (typeof window !== 'undefined' ? window.innerHeight : 720) - 280));

  const runAsync = async (fn: () => Promise<void>) => {
    setBusy(true);
    setError(null);
    try {
      await fn();
      onClose();
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusy(false);
    }
  };

  const handleAction = (id: TopologyContextActionId) => {
    if (target.kind === 'port') {
      switch (id) {
        case 'probe':
          void runAsync(() => onProbePort(target));
          return;
        case 'trace':
          onTracePort(target);
          onClose();
          return;
        case 'rename':
          setRenaming(true);
          return;
        case 'lock':
          void runAsync(() => onToggleLock(target, true, false));
          return;
        case 'unlock':
          void runAsync(() => onToggleLock(target, false, false));
          return;
        case 'force-unlock':
          void runAsync(() => onToggleLock(target, false, true));
          return;
        default:
          return;
      }
    }

    switch (id) {
      case 'toggle-take-mode':
        void runAsync(() => onToggleTakeMode(target));
        return;
      case 'open-setup':
        onOpenInternalSetup(target.deviceId);
        onClose();
        return;
      case 'open-operations':
        onOpenOperations(target.deviceId);
        onClose();
        return;
      default:
        return;
    }
  };

  const handleRenameSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    if (target.kind !== 'port') return;
    const trimmed = labelDraft.trim();
    if (onConfigurePortLabel) {
      if (modeDraft === 'Fixed' && !trimmed) {
        setError('Fixed label cannot be empty.');
        return;
      }
      void runAsync(() => onConfigurePortLabel(target, trimmed || null, modeDraft));
      return;
    }
    if (!trimmed) {
      setError('Label cannot be empty.');
      return;
    }
    void runAsync(() => onRenameLabel(target, trimmed));
  };

  return (
    <div
      ref={menuRef}
      role="menu"
      className="topo-ctx-menu"
      style={{ left, top }}
      onContextMenu={(e) => e.preventDefault()}
    >
      <div className="topo-ctx-header">
        <span className="topo-ctx-title">{target.deviceName}</span>
        <span className="topo-ctx-sub mono">
          {target.kind === 'port'
            ? `${target.direction === 'Input' ? 'IN' : 'OUT'} ${target.portIndex} · ${target.level}`
            : role}
        </span>
      </div>

      {error && <div className="topo-ctx-error">{error}</div>}

      {renaming && target.kind === 'port' ? (
        <form className="topo-ctx-rename" onSubmit={handleRenameSubmit}>
          {onConfigurePortLabel && (
            <select
              className="inline-select"
              value={modeDraft}
              onChange={(e) => setModeDraft(e.target.value as PortLabelMode)}
              disabled={busy}
              aria-label="Port label mode"
            >
              <option value="Fixed">Fixed</option>
              <option value="FollowUpstream">Follow Upstream</option>
            </select>
          )}
          <input
            type="text"
            autoFocus
            value={labelDraft}
            onChange={(e) => setLabelDraft(e.target.value)}
            disabled={busy}
            placeholder={modeDraft === 'FollowUpstream' ? 'Optional fallback label…' : 'Port label…'}
            aria-label="New port label"
          />
          <div className="topo-ctx-rename-actions">
            <button type="button" className="btn btn-secondary btn-sm" onClick={() => setRenaming(false)} disabled={busy}>
              Cancel
            </button>
            <button type="submit" className="btn btn-primary btn-sm" disabled={busy}>
              Save
            </button>
          </div>
        </form>
      ) : (
        <div className="topo-ctx-list">
          {actions.map((action) => (
            <button
              key={action.id}
              type="button"
              role="menuitem"
              className={`topo-ctx-item ${action.danger ? 'topo-ctx-item-danger' : ''}`}
              disabled={busy}
              onClick={() => handleAction(action.id)}
            >
              {action.label}
            </button>
          ))}
        </div>
      )}
    </div>
  );
}
