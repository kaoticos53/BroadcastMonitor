import type {
  Alarm,
  AlarmHistoryEntry,
  AlarmState,
  AuditLogEntry,
  AuthStatus,
  AutomationExecutionRecord,
  AutomationRule,
  AvailabilityMetricsReport,
  AvailabilityWindow,
  CaptureRouterSnapshotRequest,
  CommandResult,
  Crosspoint,
  CustomPanelDefinition,
  DeviceBlueprint,
  DeviceConfiguration,
  DeviceOperationMode,
  DeviceSummary,
  IntercomPanelState,
  LabApplyResult,
  LabFaultRequest,
  LabFaultResult,
  LoginResponse,
  MediaRecorderState,
  MibLibraryEntry,
  MibParseResult,
  NotificationChannelDto,
  NotificationDeliveryResult,
  Parameter,
  PlantConfigurationBundle,
  PlantPresetApplyResult,
  PlantPresetSummary,
  PortCompatibilityResult,
  PortLabelConfig,
  PortTechnicalSnapshot,
  RestoreRouterSnapshotRequest,
  RouterConfigurationSnapshot,
  RouterPort,
  RouterPortDirection,
  RouterRestoreResult,
  RouterSnapshot,
  RouterSnapshotDiff,
  RoutingSalvo,
  SalvoExecutionResult,
  SaveTopologyRequest,
  SendUmdRequest,
  SetIntercomKeyRequest,
  SetPortLabelRequest,
  SetSerialDirectionRequest,
  SetSignalStateRequest,
  SetTakeModeRequest,
  SignalEssence,
  SignalProbeResult,
  SimulatorDaemonStatus,
  SimulatorFaultPayload,
  SimulatorWireLogPage,
  SnmpProfile,
  SnmpProfileSummary,
  StudioLabScenario,
  SwitcherState,
  SwitchPlantModeRequest,
  SwitchPlantModeResult,
  TelemetrySample,
  TieLineExecutionResult,
  TieLineRoutePlan,
  TieLineRouteRequest,
  TopologyDrcReport,
  TopologyHierarchyReport,
  TopologyLayout,
  TopologyLiveState,
  TopologySummary,
  UmdUpdate,
  UpsertAutomationRuleRequest,
  UpsertDeviceRequest,
  UpsertNotificationChannelRequest,
  UpsertPortLabelConfigRequest,
  UpsertSalvoRequest,
  ValidateTopologyLinkRequest,
  SaveWorkspacePresetRequest,
  ImportWorkspaceRequest,
} from '../types/broadcast';

export const API_BASE = (import.meta.env.VITE_API_BASE_URL as string | undefined) ?? '';

const AUTH_TOKEN_STORAGE_KEY = 'bm_auth_token';

export function getAuthToken(): string | null {
  try {
    return window.localStorage.getItem(AUTH_TOKEN_STORAGE_KEY);
  } catch {
    return null;
  }
}

export function setAuthToken(token: string | null): void {
  try {
    if (token) {
      window.localStorage.setItem(AUTH_TOKEN_STORAGE_KEY, token);
    } else {
      window.localStorage.removeItem(AUTH_TOKEN_STORAGE_KEY);
    }
  } catch {
    // Ignore storage errors in restricted contexts.
  }
}

export class ApiError extends Error {
  readonly status: number;

  constructor(status: number, message: string) {
    super(message);
    this.name = 'ApiError';
    this.status = status;
  }
}

async function request<T>(path: string, init?: RequestInit): Promise<T> {
  const token = getAuthToken();
  const authHeaders: Record<string, string> = token ? { Authorization: `Bearer ${token}` } : {};
  const response = await fetch(`${API_BASE}${path}`, {
    ...init,
    headers: {
      'Content-Type': 'application/json',
      ...authHeaders,
      ...init?.headers,
    },
  });

  if (!response.ok) {
    let message = `HTTP ${response.status} ${response.statusText}`;
    try {
      const body = (await response.json()) as { error?: string };
      if (body.error) {
        message = body.error;
      }
    } catch {
      // Response body was not JSON.
    }
    throw new ApiError(response.status, message);
  }

  if (response.status === 204) {
    return undefined as T;
  }

  return (await response.json()) as T;
}

export const apiClient = {
  getHealth(): Promise<{ status: string; timestamp: string }> {
    return request('/api/health');
  },

  getDevices(): Promise<DeviceSummary[]> {
    return request('/api/devices');
  },

  upsertDevice(payload: UpsertDeviceRequest): Promise<DeviceSummary> {
    return request('/api/devices', {
      method: 'POST',
      body: JSON.stringify(payload),
    });
  },

  deleteDevice(deviceId: string): Promise<void> {
    return request(`/api/devices/${encodeURIComponent(deviceId)}`, {
      method: 'DELETE',
    });
  },

  getParameters(deviceId: string, refresh = false): Promise<Parameter[]> {
    const query = refresh ? '?refresh=true' : '';
    return request(`/api/devices/${encodeURIComponent(deviceId)}/parameters${query}`);
  },

  getDeviceHistory(
    deviceId: string,
    options?: { parameterId?: string; from?: string; to?: string },
  ): Promise<TelemetrySample[]> {
    const params = new URLSearchParams();
    if (options?.parameterId) {
      params.set('parameterId', options.parameterId);
    }
    if (options?.from) {
      params.set('from', options.from);
    }
    if (options?.to) {
      params.set('to', options.to);
    }
    const query = params.toString();
    return request(`/api/devices/${encodeURIComponent(deviceId)}/history${query ? `?${query}` : ''}`);
  },

  getAlarmHistory(deviceId?: string, limit = 100): Promise<AlarmHistoryEntry[]> {
    const params = new URLSearchParams();
    if (deviceId) {
      params.set('deviceId', deviceId);
    }
    params.set('limit', String(limit));
    return request(`/api/alarms/history?${params.toString()}`);
  },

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

  getTallies(deviceId: string): Promise<UmdUpdate[]> {
    return request(`/api/devices/${encodeURIComponent(deviceId)}/tallies`);
  },

  sendTally(deviceId: string, payload: SendUmdRequest): Promise<UmdUpdate> {
    return request(`/api/devices/${encodeURIComponent(deviceId)}/tallies`, {
      method: 'POST',
      body: JSON.stringify(payload),
    });
  },

  executeCommand(
    deviceId: string,
    action: string,
    args?: Record<string, unknown>,
  ): Promise<CommandResult> {
    return request(`/api/devices/${encodeURIComponent(deviceId)}/commands`, {
      method: 'POST',
      body: JSON.stringify({ action, arguments: args }),
    });
  },

  getAlarms(deviceId?: string, state?: AlarmState): Promise<Alarm[]> {
    const params = new URLSearchParams();
    if (deviceId) {
      params.set('deviceId', deviceId);
    }
    if (state) {
      params.set('state', state);
    }
    const query = params.toString();
    return request(`/api/alarms${query ? `?${query}` : ''}`);
  },

  acknowledgeAlarm(alarmId: string, acknowledgedBy?: string): Promise<Alarm> {
    return request(`/api/alarms/${encodeURIComponent(alarmId)}/ack`, {
      method: 'POST',
      body: JSON.stringify({ acknowledgedBy: acknowledgedBy ?? 'operator' }),
    });
  },

  getDeviceConfigs(): Promise<DeviceConfiguration[]> {
    return request('/api/config/devices');
  },

  createDeviceConfig(config: DeviceConfiguration): Promise<DeviceConfiguration> {
    return request('/api/config/devices', {
      method: 'POST',
      body: JSON.stringify(config),
    });
  },

  updateDeviceConfig(id: string, config: DeviceConfiguration): Promise<DeviceConfiguration> {
    return request(`/api/config/devices/${encodeURIComponent(id)}`, {
      method: 'PUT',
      body: JSON.stringify(config),
    });
  },

  deleteDeviceConfig(id: string): Promise<void> {
    return request(`/api/config/devices/${encodeURIComponent(id)}`, {
      method: 'DELETE',
    });
  },

  getProfiles(): Promise<SnmpProfileSummary[]> {
    return request('/api/config/profiles');
  },

  parseMibs(files: { fileName: string; content: string }[]): Promise<MibParseResult> {
    return request('/api/config/mibs/parse', {
      method: 'POST',
      body: JSON.stringify({ files }),
    });
  },

  getMibLibrary(): Promise<MibLibraryEntry[]> {
    return request('/api/config/mibs/library');
  },

  saveMibLibrary(files: { fileName: string; content: string }[]): Promise<MibLibraryEntry[]> {
    return request('/api/config/mibs/library', {
      method: 'POST',
      body: JSON.stringify({ files }),
    });
  },

  deleteMibLibraryFile(fileName: string): Promise<void> {
    return request(`/api/config/mibs/library/${encodeURIComponent(fileName)}`, {
      method: 'DELETE',
    });
  },

  getCustomPanels(params?: { deviceId?: string; templatesOnly?: boolean }): Promise<CustomPanelDefinition[]> {
    const query = new URLSearchParams();
    if (params?.deviceId) query.set('deviceId', params.deviceId);
    if (params?.templatesOnly) query.set('templatesOnly', 'true');
    const qs = query.toString();
    return request(`/api/panels${qs ? `?${qs}` : ''}`);
  },

  saveCustomPanel(id: string, panel: CustomPanelDefinition): Promise<CustomPanelDefinition> {
    return request(`/api/panels/${encodeURIComponent(id)}`, {
      method: 'PUT',
      body: JSON.stringify(panel),
    });
  },

  instantiateCustomPanel(
    templateId: string,
    params?: { deviceId?: string; name?: string },
  ): Promise<CustomPanelDefinition> {
    const query = new URLSearchParams();
    if (params?.deviceId) query.set('deviceId', params.deviceId);
    if (params?.name) query.set('name', params.name);
    const qs = query.toString();
    return request(`/api/panels/${encodeURIComponent(templateId)}/instantiate${qs ? `?${qs}` : ''}`, {
      method: 'POST',
    });
  },

  deleteCustomPanel(id: string): Promise<void> {
    return request(`/api/panels/${encodeURIComponent(id)}`, {
      method: 'DELETE',
    });
  },

  saveSnmpProfile(profileId: string, profile: SnmpProfile): Promise<SnmpProfile> {
    return request(`/api/config/profiles/${encodeURIComponent(profileId)}`, {
      method: 'PUT',
      body: JSON.stringify(profile),
    });
  },

  getSupportedDrivers(): Promise<string[]> {
    return request('/api/config/drivers');
  },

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

  getWorkspaces(): Promise<PlantPresetSummary[]> {
    return request('/api/workspaces');
  },

  saveWorkspace(payload: SaveWorkspacePresetRequest): Promise<PlantPresetSummary> {
    return request('/api/workspaces', {
      method: 'POST',
      body: JSON.stringify(payload),
    });
  },

  loadWorkspace(id: string): Promise<PlantPresetApplyResult> {
    return request(`/api/workspaces/${encodeURIComponent(id)}/load`, {
      method: 'POST',
    });
  },

  deleteWorkspace(id: string): Promise<void> {
    return request(`/api/workspaces/${encodeURIComponent(id)}`, {
      method: 'DELETE',
    });
  },

  exportCurrentWorkspace(): Promise<PlantConfigurationBundle> {
    return request('/api/workspaces/current/export');
  },

  importWorkspace(
    payload: ImportWorkspaceRequest,
  ): Promise<{ presetId: string; name: string; applied: boolean; result?: PlantPresetApplyResult | null }> {
    return request('/api/workspaces/import', {
      method: 'POST',
      body: JSON.stringify(payload),
    });
  },

  resetEmptyWorkspace(): Promise<PlantPresetApplyResult> {
    return request('/api/workspaces/new-empty', {
      method: 'POST',
    });
  },

  getTopologyLiveState(topologyId?: string): Promise<TopologyLiveState> {
    const query = topologyId ? `?topologyId=${encodeURIComponent(topologyId)}` : '';
    return request(`/api/topology/live-state${query}`);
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

  getCatalog(): Promise<DeviceBlueprint[]> {
    return request('/api/catalog');
  },

  getCatalogItem(blueprintId: string): Promise<DeviceBlueprint> {
    return request(`/api/catalog/${encodeURIComponent(blueprintId)}`);
  },

  saveCatalogBlueprint(
    blueprintId: string,
    blueprint: DeviceBlueprint,
  ): Promise<DeviceBlueprint> {
    return request(`/api/catalog/${encodeURIComponent(blueprintId)}`, {
      method: 'PUT',
      body: JSON.stringify(blueprint),
    });
  },

  deleteCatalogBlueprint(blueprintId: string): Promise<void> {
    return request(`/api/catalog/${encodeURIComponent(blueprintId)}`, {
      method: 'DELETE',
    });
  },

  validateTopologyLink(payload: ValidateTopologyLinkRequest): Promise<PortCompatibilityResult> {
    return request('/api/topology/validate-link', {
      method: 'POST',
      body: JSON.stringify(payload),
    });
  },

  getSwitcherState(deviceId: string): Promise<SwitcherState> {
    return request(`/api/devices/${encodeURIComponent(deviceId)}/switcher`);
  },

  selectSwitcherPreview(deviceId: string, sourceIndex: number): Promise<SwitcherState> {
    return request(`/api/devices/${encodeURIComponent(deviceId)}/switcher/preview`, {
      method: 'POST',
      body: JSON.stringify({ sourceIndex }),
    });
  },

  selectSwitcherProgram(deviceId: string, sourceIndex: number): Promise<SwitcherState> {
    return request(`/api/devices/${encodeURIComponent(deviceId)}/switcher/program`, {
      method: 'POST',
      body: JSON.stringify({ sourceIndex }),
    });
  },

  cutSwitcher(deviceId: string): Promise<SwitcherState> {
    return request(`/api/devices/${encodeURIComponent(deviceId)}/switcher/cut`, {
      method: 'POST',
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

  getLabScenarios(): Promise<StudioLabScenario[]> {
    return request('/api/lab/scenarios');
  },

  applyLabScenario(scenarioId: string): Promise<LabApplyResult> {
    return request(`/api/lab/scenarios/${encodeURIComponent(scenarioId)}/apply`, {
      method: 'POST',
    });
  },

  injectLabFault(payload: LabFaultRequest): Promise<LabFaultResult> {
    return request('/api/lab/faults', {
      method: 'POST',
      body: JSON.stringify(payload),
    });
  },

  getAuthMe(): Promise<AuthStatus> {
    return request('/api/auth/me');
  },

  login(username: string, password: string): Promise<LoginResponse> {
    return request('/api/auth/login', {
      method: 'POST',
      body: JSON.stringify({ username, password }),
    });
  },

  getAuditLogs(options?: { action?: string; actor?: string; limit?: number }): Promise<AuditLogEntry[]> {
    const params = new URLSearchParams();
    if (options?.action) params.set('action', options.action);
    if (options?.actor) params.set('actor', options.actor);
    if (options?.limit) params.set('limit', String(options.limit));
    const query = params.toString();
    return request(`/api/audit${query ? `?${query}` : ''}`);
  },

  getAutomationRules(): Promise<AutomationRule[]> {
    return request('/api/automation/rules');
  },

  createAutomationRule(payload: UpsertAutomationRuleRequest): Promise<AutomationRule> {
    return request('/api/automation/rules', {
      method: 'POST',
      body: JSON.stringify(payload),
    });
  },

  updateAutomationRule(ruleId: string, payload: UpsertAutomationRuleRequest): Promise<AutomationRule> {
    return request(`/api/automation/rules/${encodeURIComponent(ruleId)}`, {
      method: 'PUT',
      body: JSON.stringify(payload),
    });
  },

  deleteAutomationRule(ruleId: string): Promise<void> {
    return request(`/api/automation/rules/${encodeURIComponent(ruleId)}`, {
      method: 'DELETE',
    });
  },

  testAutomationRule(ruleId: string, dryRun = true): Promise<AutomationExecutionRecord> {
    return request(`/api/automation/rules/${encodeURIComponent(ruleId)}/test`, {
      method: 'POST',
      body: JSON.stringify({ dryRun }),
    });
  },

  getAutomationExecutions(ruleId?: string, limit = 100): Promise<AutomationExecutionRecord[]> {
    const params = new URLSearchParams();
    if (ruleId) params.set('ruleId', ruleId);
    params.set('limit', String(limit));
    return request(`/api/automation/executions?${params.toString()}`);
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

  getMediaRecorderState(deviceId: string): Promise<MediaRecorderState> {
    return request(`/api/devices/${encodeURIComponent(deviceId)}/recorder`);
  },

  recorderPlay(deviceId: string, speed = 100): Promise<MediaRecorderState> {
    return request(`/api/devices/${encodeURIComponent(deviceId)}/recorder/play`, {
      method: 'POST',
      body: JSON.stringify({ speed }),
    });
  },

  recorderStop(deviceId: string): Promise<MediaRecorderState> {
    return request(`/api/devices/${encodeURIComponent(deviceId)}/recorder/stop`, {
      method: 'POST',
    });
  },

  recorderRecord(deviceId: string, clipName?: string): Promise<MediaRecorderState> {
    return request(`/api/devices/${encodeURIComponent(deviceId)}/recorder/record`, {
      method: 'POST',
      body: JSON.stringify({ clipName: clipName?.trim() || null }),
    });
  },

  recorderSelectSlot(deviceId: string, slotId: number): Promise<MediaRecorderState> {
    return request(`/api/devices/${encodeURIComponent(deviceId)}/recorder/slot`, {
      method: 'POST',
      body: JSON.stringify({ slotId }),
    });
  },

  recorderSelectClip(deviceId: string, clipId: number): Promise<MediaRecorderState> {
    return request(`/api/devices/${encodeURIComponent(deviceId)}/recorder/clip`, {
      method: 'POST',
      body: JSON.stringify({ clipId }),
    });
  },

  getNotificationChannels(): Promise<NotificationChannelDto[]> {
    return request('/api/notifications/channels');
  },

  createNotificationChannel(payload: UpsertNotificationChannelRequest): Promise<NotificationChannelDto> {
    return request('/api/notifications/channels', {
      method: 'POST',
      body: JSON.stringify(payload),
    });
  },

  updateNotificationChannel(
    id: string,
    payload: UpsertNotificationChannelRequest,
  ): Promise<NotificationChannelDto> {
    return request(`/api/notifications/channels/${encodeURIComponent(id)}`, {
      method: 'PUT',
      body: JSON.stringify(payload),
    });
  },

  deleteNotificationChannel(id: string): Promise<void> {
    return request(`/api/notifications/channels/${encodeURIComponent(id)}`, {
      method: 'DELETE',
    });
  },

  testNotificationChannel(id: string): Promise<NotificationDeliveryResult> {
    return request(`/api/notifications/channels/${encodeURIComponent(id)}/test`, {
      method: 'POST',
    });
  },

  getAvailabilityMetrics(window: AvailabilityWindow = '24h'): Promise<AvailabilityMetricsReport> {
    return request(`/api/metrics/availability?window=${encodeURIComponent(window)}`);
  },

  switchDeviceMode(deviceId: string, mode: DeviceOperationMode): Promise<DeviceConfiguration> {
    return request(`/api/config/devices/${encodeURIComponent(deviceId)}/mode`, {
      method: 'POST',
      body: JSON.stringify({ mode }),
    });
  },

  switchPlantMode(payload: SwitchPlantModeRequest): Promise<SwitchPlantModeResult> {
    return request('/api/config/devices/switch-mode', {
      method: 'POST',
      body: JSON.stringify(payload),
    });
  },

  getSimulators(): Promise<SimulatorDaemonStatus> {
    return request('/api/simulators');
  },

  getSimulatorWireLog(deviceId: string, sinceSeq = 0, limit = 100): Promise<SimulatorWireLogPage> {
    return request(
      `/api/simulators/${encodeURIComponent(deviceId)}/wire-log?sinceSeq=${sinceSeq}&limit=${limit}`,
    );
  },

  clearSimulatorWireLog(deviceId: string): Promise<void> {
    return request(`/api/simulators/${encodeURIComponent(deviceId)}/wire-log`, {
      method: 'DELETE',
    });
  },

  getSimulatorState(deviceId: string): Promise<Record<string, unknown>> {
    return request(`/api/simulators/${encodeURIComponent(deviceId)}/state`);
  },

  executeSimulatorAction(
    deviceId: string,
    payload: Record<string, unknown>,
  ): Promise<Record<string, unknown>> {
    return request(`/api/simulators/${encodeURIComponent(deviceId)}/action`, {
      method: 'POST',
      body: JSON.stringify(payload),
    });
  },

  applySimulatorFault(
    deviceId: string,
    payload: SimulatorFaultPayload,
  ): Promise<Record<string, unknown>> {
    return request(`/api/simulators/${encodeURIComponent(deviceId)}/faults`, {
      method: 'POST',
      body: JSON.stringify(payload),
    });
  },

  getIntercomState(deviceId: string): Promise<IntercomPanelState> {
    return request(`/api/devices/${encodeURIComponent(deviceId)}/intercom`);
  },

  setIntercomKey(
    deviceId: string,
    keyIndex: number,
    payload: SetIntercomKeyRequest,
  ): Promise<IntercomPanelState> {
    return request(
      `/api/devices/${encodeURIComponent(deviceId)}/intercom/keys/${keyIndex}`,
      {
        method: 'POST',
        body: JSON.stringify(payload),
      },
    );
  },

  getIntercomAudioWsUrl(deviceId: string): string {
    const base = API_BASE
      ? API_BASE.replace(/^http/i, 'ws')
      : `${window.location.protocol === 'https:' ? 'wss:' : 'ws:'}//${window.location.host}`;
    const token = getAuthToken();
    const query = token ? `?access_token=${encodeURIComponent(token)}` : '';
    return `${base}/api/devices/${encodeURIComponent(deviceId)}/intercom/audio${query}`;
  },
};
