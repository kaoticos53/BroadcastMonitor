import type { CustomPanelDefinition } from '../../types/panels';
import { request } from './httpClient';

export const panelsApi = {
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
};
