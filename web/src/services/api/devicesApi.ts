import type {
  Alarm,
  AlarmHistoryEntry,
  AlarmState,
  CommandResult,
  DeviceSummary,
  Parameter,
  TelemetrySample,
  UpsertDeviceRequest,
} from '../../types/core';
import type {
  IntercomPanelState,
  MediaRecorderState,
  SendUmdRequest,
  SetIntercomKeyRequest,
  SwitcherState,
  UmdUpdate,
} from '../../types/routing';
import { API_BASE, getAuthToken, request } from './httpClient';

export const devicesApi = {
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
