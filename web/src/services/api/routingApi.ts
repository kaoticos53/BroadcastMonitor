import type { RouterPortDirection } from '../../types/core';
import type {
  CaptureRouterSnapshotRequest,
  Crosspoint,
  RestoreRouterSnapshotRequest,
  RouterConfigurationSnapshot,
  RouterPort,
  RouterRestoreResult,
  RouterSnapshot,
  RouterSnapshotDiff,
  RoutingSalvo,
  SalvoExecutionResult,
  SetPortLabelRequest,
  SetSerialDirectionRequest,
  SetTakeModeRequest,
  TieLineExecutionResult,
  TieLineRoutePlan,
  TieLineRouteRequest,
  UpsertSalvoRequest,
} from '../../types/routing';
import type {
  PortLabelConfig,
  UpsertPortLabelConfigRequest,
} from '../../types/topology';
import { request } from './httpClient';

export const routingApi = {
  getPorts(deviceId: string): Promise<RouterPort[]> {
    return request(`/api/devices/${encodeURIComponent(deviceId)}/ports`);
  },

  getCrosspoints(deviceId: string): Promise<Crosspoint[]> {
    return request(`/api/devices/${encodeURIComponent(deviceId)}/crosspoints`);
  },

  routeCrosspoint(
    deviceId: string,
    destinationIndex: number,
    sourceIndex: number,
    level = 'Video',
  ): Promise<Crosspoint> {
    return request(`/api/devices/${encodeURIComponent(deviceId)}/take`, {
      method: 'POST',
      body: JSON.stringify({ destinationIndex, sourceIndex, level }),
    });
  },

  setOutputLock(
    deviceId: string,
    destinationIndex: number,
    isLocked: boolean,
    level = 'Video',
    forceUnlock = false,
  ): Promise<Crosspoint> {
    const action = isLocked ? 'lock' : 'unlock';
    return request(
      `/api/devices/${encodeURIComponent(deviceId)}/outputs/${destinationIndex}/${action}`,
      {
        method: 'POST',
        body: JSON.stringify({ level, forceUnlock }),
      },
    );
  },

  getRouterConfig(deviceId: string): Promise<RouterConfigurationSnapshot> {
    return request(`/api/devices/${encodeURIComponent(deviceId)}/router-config`);
  },

  setPortLabel(
    deviceId: string,
    payload: SetPortLabelRequest,
  ): Promise<{ deviceId: string; direction: string; level: string; index: number; label: string }> {
    return request(`/api/devices/${encodeURIComponent(deviceId)}/ports/label`, {
      method: 'PUT',
      body: JSON.stringify(payload),
    });
  },

  setTakeMode(
    deviceId: string,
    payload: SetTakeModeRequest,
  ): Promise<RouterConfigurationSnapshot> {
    return request(`/api/devices/${encodeURIComponent(deviceId)}/router-config/take-mode`, {
      method: 'PUT',
      body: JSON.stringify(payload),
    });
  },

  setSerialDirection(
    deviceId: string,
    payload: SetSerialDirectionRequest,
  ): Promise<RouterConfigurationSnapshot> {
    return request(`/api/devices/${encodeURIComponent(deviceId)}/router-config/serial-direction`, {
      method: 'PUT',
      body: JSON.stringify(payload),
    });
  },

  getSalvos(): Promise<RoutingSalvo[]> {
    return request('/api/salvos');
  },

  createSalvo(payload: UpsertSalvoRequest): Promise<RoutingSalvo> {
    return request('/api/salvos', {
      method: 'POST',
      body: JSON.stringify(payload),
    });
  },

  updateSalvo(salvoId: string, payload: UpsertSalvoRequest): Promise<RoutingSalvo> {
    return request(`/api/salvos/${encodeURIComponent(salvoId)}`, {
      method: 'PUT',
      body: JSON.stringify(payload),
    });
  },

  deleteSalvo(salvoId: string): Promise<void> {
    return request(`/api/salvos/${encodeURIComponent(salvoId)}`, {
      method: 'DELETE',
    });
  },

  executeSalvo(salvoId: string): Promise<SalvoExecutionResult> {
    return request(`/api/salvos/${encodeURIComponent(salvoId)}/execute`, {
      method: 'POST',
    });
  },

  getPortLabels(deviceId: string): Promise<PortLabelConfig[]> {
    return request(`/api/devices/${encodeURIComponent(deviceId)}/port-labels`);
  },

  upsertPortLabel(deviceId: string, payload: UpsertPortLabelConfigRequest): Promise<PortLabelConfig> {
    return request(`/api/devices/${encodeURIComponent(deviceId)}/port-labels`, {
      method: 'PUT',
      body: JSON.stringify(payload),
    });
  },

  deletePortLabel(
    deviceId: string,
    direction: RouterPortDirection,
    portIndex: number,
    level = 'Video',
  ): Promise<void> {
    const params = new URLSearchParams({
      direction,
      portIndex: String(portIndex),
      level,
    });
    return request(`/api/devices/${encodeURIComponent(deviceId)}/port-labels?${params.toString()}`, {
      method: 'DELETE',
    });
  },

  planTieLineRoute(payload: TieLineRouteRequest): Promise<TieLineRoutePlan> {
    return request('/api/routing/tieline/plan', {
      method: 'POST',
      body: JSON.stringify(payload),
    });
  },

  executeTieLineRoute(payload: TieLineRouteRequest): Promise<TieLineExecutionResult> {
    return request('/api/routing/tieline/execute', {
      method: 'POST',
      body: JSON.stringify(payload),
    });
  },

  getRouterSnapshots(deviceId: string): Promise<RouterSnapshot[]> {
    return request(`/api/devices/${encodeURIComponent(deviceId)}/snapshots`);
  },

  captureRouterSnapshot(deviceId: string, payload: CaptureRouterSnapshotRequest): Promise<RouterSnapshot> {
    return request(`/api/devices/${encodeURIComponent(deviceId)}/snapshots`, {
      method: 'POST',
      body: JSON.stringify(payload),
    });
  },

  deleteRouterSnapshot(deviceId: string, snapshotId: string): Promise<void> {
    return request(
      `/api/devices/${encodeURIComponent(deviceId)}/snapshots/${encodeURIComponent(snapshotId)}`,
      { method: 'DELETE' },
    );
  },

  diffRouterSnapshot(deviceId: string, snapshotId: string): Promise<RouterSnapshotDiff> {
    return request(
      `/api/devices/${encodeURIComponent(deviceId)}/snapshots/${encodeURIComponent(snapshotId)}/diff`,
    );
  },

  restoreRouterSnapshot(
    deviceId: string,
    snapshotId: string,
    payload: RestoreRouterSnapshotRequest,
  ): Promise<RouterRestoreResult> {
    return request(
      `/api/devices/${encodeURIComponent(deviceId)}/snapshots/${encodeURIComponent(snapshotId)}/restore`,
      {
        method: 'POST',
        body: JSON.stringify(payload),
      },
    );
  },
};
