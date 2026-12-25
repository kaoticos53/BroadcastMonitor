import { useEffect, useState } from 'react';
import { RouterMatrixPanel } from '../../components/routing/RouterMatrixPanel';
import { apiClient } from '../../services/apiClient';
import type { Crosspoint, RouterPort } from '../../types/broadcast';
import type { WidgetPlugin, WidgetRendererProps } from '../registry/types';

export function RouterMiniWidget({ widget, ctx }: WidgetRendererProps) {
  const deviceId = widget.binding.deviceId ?? '';
  const device = ctx.devices.find((d) => d.id === deviceId);
  const ports = ctx.portsByDevice[deviceId] ?? [];
  const crosspoints = ctx.crosspointsByDevice[deviceId] ?? [];
  const canOperate = ctx.canOperate;

  const [fetchedPorts, setFetchedPorts] = useState<RouterPort[] | null>(null);
  const [fetchedCrosspoints, setFetchedCrosspoints] = useState<Crosspoint[] | null>(null);
  const [error, setError] = useState<string | null>(null);

  const resolvedDeviceId = device?.id;

  useEffect(() => {
    setFetchedPorts(null);
    setFetchedCrosspoints(null);
    setError(null);
  }, [resolvedDeviceId]);

  useEffect(() => {
    if (!resolvedDeviceId) return;
    if (ports.length > 0 && crosspoints.length > 0) return;

    let cancelled = false;
    Promise.all([
      ports.length > 0 ? Promise.resolve(ports) : apiClient.getPorts(resolvedDeviceId),
      crosspoints.length > 0
        ? Promise.resolve(crosspoints)
        : apiClient.getCrosspoints(resolvedDeviceId),
    ])
      .then(([nextPorts, nextCrosspoints]) => {
        if (cancelled) return;
        if (ports.length === 0) setFetchedPorts(nextPorts);
        if (crosspoints.length === 0) setFetchedCrosspoints(nextCrosspoints);
      })
      .catch((err) => {
        if (!cancelled) {
          setError(err instanceof Error ? err.message : String(err));
        }
      });

    return () => {
      cancelled = true;
    };
  }, [resolvedDeviceId, ports, crosspoints]);

  if (!device) {
    return (
      <div className="cp-empty-widget muted-xs">
        Selecciona una matriz en el inspector del widget.
      </div>
    );
  }

  const effectivePorts = ports.length > 0 ? ports : (fetchedPorts ?? []);
  const effectiveCrosspoints = fetchedCrosspoints !== null ? fetchedCrosspoints : crosspoints;

  const refreshCrosspoints = async () => {
    const next = await apiClient.getCrosspoints(device.id);
    setFetchedCrosspoints(next);
  };

  const handleRoute = async (destinationIndex: number, sourceIndex: number, level: string) => {
    if (!canOperate) {
      throw new Error('Tu rol actual es de solo lectura.');
    }
    setError(null);
    await apiClient.routeCrosspoint(device.id, destinationIndex, sourceIndex, level);
    await refreshCrosspoints();
  };

  const handleToggleLock = async (
    destinationIndex: number,
    isLocked: boolean,
    level: string,
    forceUnlock = false,
  ) => {
    if (!canOperate) {
      throw new Error('Tu rol actual es de solo lectura.');
    }
    setError(null);
    await apiClient.setOutputLock(device.id, destinationIndex, isLocked, level, forceUnlock);
    await refreshCrosspoints();
  };

  return (
    <div className="cp-router-mini">
      <RouterMatrixPanel
        device={device}
        ports={effectivePorts}
        crosspoints={effectiveCrosspoints}
        error={error}
        isAdmin={canOperate}
        onRoute={handleRoute}
        onToggleLock={(dest, locked, level) => handleToggleLock(dest, locked, level, false)}
        onForceUnlock={(dest, level) => handleToggleLock(dest, false, level, true)}
      />
    </div>
  );
}

export const routerMiniWidget: WidgetPlugin = {
  type: 'RouterMini',
  label: '+ Mini-Matriz',
  defaultTitle: 'Control Matriz',
  category: 'control',
  defaultGrid: { colSpan: 12, rowSpan: 2 },
  defaultCanvas: { width: 640, height: 384 },
  createDefaults: ({ preferredDeviceId, runtime }) => {
    const routerFallback = runtime.devices.find((d) =>
      d.capabilities.includes('RouterControl'),
    )?.id;
    const devId = preferredDeviceId || routerFallback || runtime.devices[0]?.id || '';
    return {
      binding: {
        deviceId: devId || null,
        parameterId: runtime.parametersByDevice[devId]?.[0]?.id ?? null,
      },
    };
  },
  Renderer: RouterMiniWidget,
};
