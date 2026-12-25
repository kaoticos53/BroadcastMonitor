import type {
  AutomationExecutionRecord,
  AutomationRule,
  ImportWorkspaceRequest,
  LabApplyResult,
  LabFaultRequest,
  LabFaultResult,
  PlantConfigurationBundle,
  PlantPresetApplyResult,
  PlantPresetSummary,
  SaveWorkspacePresetRequest,
  SimulatorDaemonStatus,
  SimulatorFaultPayload,
  SimulatorWireLogPage,
  StudioLabScenario,
  UpsertAutomationRuleRequest,
} from '../../types/automation-and-lab';
import type {
  AuditLogEntry,
  AuthStatus,
  AvailabilityMetricsReport,
  AvailabilityWindow,
  LoginResponse,
  NotificationChannelDto,
  NotificationDeliveryResult,
  UpsertNotificationChannelRequest,
} from '../../types/core';
import { request } from './httpClient';

export const systemAndLabApi = {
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
};
