import type {
  PortCompatibilityResult,
  ValidateTopologyLinkRequest,
} from '../../types/catalog-and-snmp';
import type {
  PortTechnicalSnapshot,
  SaveTopologyRequest,
  SetSignalStateRequest,
  SignalEssence,
  SignalProbeResult,
  TopologyDrcReport,
  TopologyHierarchyReport,
  TopologyLayout,
  TopologyLiveState,
  TopologySummary,
} from '../../types/topology';
import { request } from './httpClient';

export const topologyApi = {
  getTopology(): Promise<TopologyLayout> {
    return request('/api/topology');
  },

  saveTopology(payload: SaveTopologyRequest): Promise<TopologyLayout> {
    return request('/api/topology', {
      method: 'PUT',
      body: JSON.stringify(payload),
    });
  },

  getTopologies(): Promise<TopologySummary[]> {
    return request('/api/topologies');
  },

  getTopologyById(topologyId: string): Promise<TopologyLayout> {
    return request(`/api/topologies/${encodeURIComponent(topologyId)}`);
  },

  getTopologyHierarchy(topologyId: string): Promise<TopologyHierarchyReport> {
    return request(`/api/topologies/${encodeURIComponent(topologyId)}/hierarchy`);
  },

  saveTopologyById(
    topologyId: string,
    payload: SaveTopologyRequest,
    options?: { syncParent?: boolean },
  ): Promise<TopologyLayout> {
    const query = options?.syncParent ? '?syncParent=true' : '';
    return request(`/api/topologies/${encodeURIComponent(topologyId)}${query}`, {
      method: 'PUT',
      body: JSON.stringify(payload),
    });
  },

  deleteTopology(topologyId: string): Promise<void> {
    return request(`/api/topologies/${encodeURIComponent(topologyId)}`, {
      method: 'DELETE',
    });
  },

  getTopologyLiveState(topologyId?: string): Promise<TopologyLiveState> {
    const query = topologyId ? `?topologyId=${encodeURIComponent(topologyId)}` : '';
    return request(`/api/topology/live-state${query}`);
  },

  validateTopologyLink(payload: ValidateTopologyLinkRequest): Promise<PortCompatibilityResult> {
    return request('/api/topology/validate-link', {
      method: 'POST',
      body: JSON.stringify(payload),
    });
  },

  getTopologySignals(topologyId: string): Promise<Record<string, SignalEssence | null>> {
    return request(`/api/topology/${encodeURIComponent(topologyId)}/signals`);
  },

  getTopologyDrc(): Promise<TopologyDrcReport> {
    return request('/api/topology/drc');
  },

  probeTopologyPoint(
    topologyId: string,
    options: { nodeId: string; portIndex?: number | null; direction?: 'in' | 'out'; level?: string },
  ): Promise<SignalProbeResult> {
    const params = new URLSearchParams();
    params.set('nodeId', options.nodeId);
    if (options.portIndex !== null && options.portIndex !== undefined) {
      params.set('portIndex', String(options.portIndex));
    }
    if (options.direction) params.set('direction', options.direction);
    if (options.level) params.set('level', options.level);
    return request(`/api/topology/${encodeURIComponent(topologyId)}/probe?${params.toString()}`);
  },

  getPortTelemetry(
    topologyId: string,
    query: { nodeId: string; portIndex: number; direction: 'in' | 'out'; level?: string },
    signal?: AbortSignal,
  ): Promise<PortTechnicalSnapshot> {
    const params = new URLSearchParams({
      nodeId: query.nodeId,
      portIndex: String(query.portIndex),
      direction: query.direction,
    });
    if (query.level) params.set('level', query.level);
    return request(
      `/api/topology/${encodeURIComponent(topologyId)}/port-telemetry?${params.toString()}`,
      signal ? { signal } : undefined,
    );
  },

  setDeviceSignalState(deviceId: string, payload: SetSignalStateRequest): Promise<SignalEssence> {
    return request(`/api/devices/${encodeURIComponent(deviceId)}/signal-state`, {
      method: 'POST',
      body: JSON.stringify(payload),
    });
  },
};
