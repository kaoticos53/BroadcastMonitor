import { catalogAndSnmpApi } from './api/catalogAndSnmpApi';
import { devicesApi } from './api/devicesApi';
import { panelsApi } from './api/panelsApi';
import { routingApi } from './api/routingApi';
import { systemAndLabApi } from './api/systemAndLabApi';
import { topologyApi } from './api/topologyApi';

export { API_BASE, ApiError, getAuthToken, setAuthToken } from './api/httpClient';

export const apiClient = {
  ...devicesApi,
  ...routingApi,
  ...topologyApi,
  ...catalogAndSnmpApi,
  ...panelsApi,
  ...systemAndLabApi,
};
