import type {
  DeviceBlueprint,
  MibLibraryEntry,
  MibParseResult,
  SnmpProfile,
  SnmpProfileSummary,
} from '../../types/catalog-and-snmp';
import type {
  DeviceConfiguration,
  DeviceOperationMode,
  SwitchPlantModeRequest,
  SwitchPlantModeResult,
} from '../../types/core';
import { request } from './httpClient';

export const catalogAndSnmpApi = {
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

  saveSnmpProfile(profileId: string, profile: SnmpProfile): Promise<SnmpProfile> {
    return request(`/api/config/profiles/${encodeURIComponent(profileId)}`, {
      method: 'PUT',
      body: JSON.stringify(profile),
    });
  },

  getSupportedDrivers(): Promise<string[]> {
    return request('/api/config/drivers');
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
};
