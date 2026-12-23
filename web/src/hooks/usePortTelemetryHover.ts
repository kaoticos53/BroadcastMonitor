import { useCallback, useEffect, useRef, useState } from 'react';
import { apiClient } from '../services/apiClient';
import type { PortTechnicalSnapshot } from '../types/broadcast';

export interface PortHoverTarget {
  nodeId: string;
  portIndex: number;
  direction: 'in' | 'out';
  level: string;
}

export interface PortHoverAnchor {
  x: number;
  y: number;
}

export interface PortTelemetryHoverOptions {
  topologyId?: string | null;
  disabled?: boolean;
  cacheVersion?: number;
  openDelayMs?: number;
  closeGraceMs?: number;
  cacheTtlMs?: number;
  fetcher?: (
    topologyId: string,
    query: { nodeId: string; portIndex: number; direction: 'in' | 'out'; level?: string },
    signal?: AbortSignal,
  ) => Promise<PortTechnicalSnapshot>;
}

export interface PortTelemetryHoverState {
  open: boolean;
  loading: boolean;
  error: string | null;
  target: PortHoverTarget | null;
  anchor: PortHoverAnchor;
  snapshot: PortTechnicalSnapshot | null;
  onPortHoverStart: (
    target: PortHoverTarget,
    anchor: PortHoverAnchor,
  ) => void;
  onPortHoverEnd: () => void;
  onTooltipMouseEnter: () => void;
  onTooltipMouseLeave: () => void;
  dismiss: () => void;
}

interface CacheEntry {
  snapshot: PortTechnicalSnapshot;
  expiresAt: number;
}

function makeCacheKey(topologyId: string, target: PortHoverTarget): string {
  return `${topologyId}:${target.nodeId}:${target.direction}:${target.level.toLowerCase()}:${target.portIndex}`;
}

export function usePortTelemetryHover({
  topologyId,
  disabled = false,
  cacheVersion = 0,
  openDelayMs = 250,
  closeGraceMs = 150,
  cacheTtlMs = 2000,
  fetcher = apiClient.getPortTelemetry,
}: PortTelemetryHoverOptions): PortTelemetryHoverState {
  const [open, setOpen] = useState(false);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [target, setTarget] = useState<PortHoverTarget | null>(null);
  const [anchor, setAnchor] = useState<PortHoverAnchor>({ x: 0, y: 0 });
  const [snapshot, setSnapshot] = useState<PortTechnicalSnapshot | null>(null);

  const openTimerRef = useRef<number | null>(null);
  const closeTimerRef = useRef<number | null>(null);
  const abortRef = useRef<AbortController | null>(null);
  const cacheRef = useRef<Map<string, CacheEntry>>(new Map());
  const mountedRef = useRef(true);
  const cacheVersionRef = useRef(cacheVersion);

  const clearTimers = useCallback(() => {
    if (openTimerRef.current !== null) {
      window.clearTimeout(openTimerRef.current);
      openTimerRef.current = null;
    }
    if (closeTimerRef.current !== null) {
      window.clearTimeout(closeTimerRef.current);
      closeTimerRef.current = null;
    }
  }, []);

  const abortInFlight = useCallback(() => {
    if (abortRef.current) {
      abortRef.current.abort();
      abortRef.current = null;
    }
  }, []);

  const dismiss = useCallback(() => {
    clearTimers();
    abortInFlight();
    setOpen(false);
    setLoading(false);
    setError(null);
    setTarget(null);
    setSnapshot(null);
  }, [clearTimers, abortInFlight]);

  // Clear TTL cache whenever live telemetry/routing/label SignalR updates arrive.
  useEffect(() => {
    if (cacheVersionRef.current !== cacheVersion) {
      cacheVersionRef.current = cacheVersion;
      cacheRef.current.clear();
    }
  }, [cacheVersion]);

  useEffect(() => {
    if (disabled) {
      dismiss();
    }
  }, [disabled, dismiss]);

  useEffect(() => {
    mountedRef.current = true;
    return () => {
      mountedRef.current = false;
      clearTimers();
      abortInFlight();
    };
  }, [clearTimers, abortInFlight]);

  useEffect(() => {
    if (!open) return;
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        dismiss();
      }
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [open, dismiss]);

  const onPortHoverStart = useCallback(
    (nextTarget: PortHoverTarget, nextAnchor: PortHoverAnchor) => {
      if (disabled || !topologyId) return;

      clearTimers();
      abortInFlight();

      openTimerRef.current = window.setTimeout(() => {
        openTimerRef.current = null;
        if (!mountedRef.current) return;

        const key = makeCacheKey(topologyId, nextTarget);
        const now = Date.now();
        const cached = cacheRef.current.get(key);

        setTarget(nextTarget);
        setAnchor(nextAnchor);
        setError(null);
        setOpen(true);

        if (cached && cached.expiresAt > now) {
          setSnapshot(cached.snapshot);
          setLoading(false);
          return;
        }

        const controller = new AbortController();
        abortRef.current = controller;
        setLoading(true);
        setSnapshot(null);

        void fetcher(
          topologyId,
          {
            nodeId: nextTarget.nodeId,
            portIndex: nextTarget.portIndex,
            direction: nextTarget.direction,
            level: nextTarget.level,
          },
          controller.signal,
        )
          .then((result) => {
            if (!mountedRef.current || controller.signal.aborted) return;
            cacheRef.current.set(key, {
              snapshot: result,
              expiresAt: Date.now() + cacheTtlMs,
            });
            setSnapshot(result);
            setLoading(false);
            setError(null);
          })
          .catch((err: unknown) => {
            if (!mountedRef.current || controller.signal.aborted) return;
            if (err instanceof DOMException && err.name === 'AbortError') return;
            if (err instanceof Error && err.name === 'AbortError') return;
            setLoading(false);
            setError(err instanceof Error ? err.message : String(err));
          });
      }, openDelayMs);
    },
    [disabled, topologyId, clearTimers, abortInFlight, openDelayMs, fetcher, cacheTtlMs],
  );

  const onPortHoverEnd = useCallback(() => {
    if (openTimerRef.current !== null) {
      window.clearTimeout(openTimerRef.current);
      openTimerRef.current = null;
    }
    if (closeTimerRef.current !== null) {
      window.clearTimeout(closeTimerRef.current);
    }
    closeTimerRef.current = window.setTimeout(() => {
      closeTimerRef.current = null;
      abortInFlight();
      if (!mountedRef.current) return;
      setOpen(false);
      setLoading(false);
    }, closeGraceMs);
  }, [closeGraceMs, abortInFlight]);

  const onTooltipMouseEnter = useCallback(() => {
    if (closeTimerRef.current !== null) {
      window.clearTimeout(closeTimerRef.current);
      closeTimerRef.current = null;
    }
  }, []);

  const onTooltipMouseLeave = useCallback(() => {
    onPortHoverEnd();
  }, [onPortHoverEnd]);

  return {
    open,
    loading,
    error,
    target,
    anchor,
    snapshot,
    onPortHoverStart,
    onPortHoverEnd,
    onTooltipMouseEnter,
    onTooltipMouseLeave,
    dismiss,
  };
}
