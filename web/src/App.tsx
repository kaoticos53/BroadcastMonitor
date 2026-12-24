import { Suspense, lazy, useCallback, useEffect, useMemo, useState, type ReactNode } from 'react';
import { AlarmConsole } from './components/AlarmConsole';
import { CollapsibleOpsPanel } from './components/CollapsibleOpsPanel';
import { DeviceConfigModal } from './components/DeviceConfigModal';
import { DeviceList } from './components/DeviceList';
import { IntercomPanelView } from './components/IntercomPanelView';
import { LoginModal } from './components/LoginModal';
import { ParametersPanel } from './components/ParametersPanel';
import { RouterMatrixPanel } from './components/RouterMatrixPanel';
import { SalvoPanel } from './components/SalvoPanel';
import { StatusBar } from './components/StatusBar';
import { TallyDisplayPanel } from './components/TallyDisplayPanel';
import { TieLineRouterPanel } from './components/TieLineRouterPanel';
import { useMonitoringHub } from './hooks/useMonitoringHub';
import { ApiError, apiClient, getAuthToken, setAuthToken } from './services/apiClient';

const AuditLogPanel = lazy(() =>
  import('./components/AuditLogPanel').then((m) => ({ default: m.AuditLogPanel })),
);
const CustomPanelsView = lazy(() =>
  import('./components/panels/CustomPanelsView').then((m) => ({ default: m.CustomPanelsView })),
);
const AutomationRulesPanel = lazy(() =>
  import('./components/AutomationRulesPanel').then((m) => ({ default: m.AutomationRulesPanel })),
);
const DeviceDetailPanel = lazy(() =>
  import('./components/DeviceDetailPanel').then((m) => ({ default: m.DeviceDetailPanel })),
);
const McrWallView = lazy(() =>
  import('./components/McrWallView').then((m) => ({ default: m.McrWallView })),
);
const MediaRecorderPanel = lazy(() =>
  import('./components/MediaRecorderPanel').then((m) => ({ default: m.MediaRecorderPanel })),
);
const NotificationsPanel = lazy(() =>
  import('./components/NotificationsPanel').then((m) => ({ default: m.NotificationsPanel })),
);
const StudioLabDrawer = lazy(() =>
  import('./components/StudioLabDrawer').then((m) => ({ default: m.StudioLabDrawer })),
);
const SimulatorBenchView = lazy(() =>
  import('./components/simulators/SimulatorBenchView').then((m) => ({ default: m.SimulatorBenchView })),
);
const TopologyView = lazy(() =>
  import('./components/TopologyView').then((m) => ({ default: m.TopologyView })),
);
const VideohubSetupPanel = lazy(() =>
  import('./components/VideohubSetupPanel').then((m) => ({ default: m.VideohubSetupPanel })),
);
const VirtualStudioView = lazy(() =>
  import('./components/VirtualStudioView').then((m) => ({ default: m.VirtualStudioView })),
);
const WorkspaceConfigsModal = lazy(() =>
  import('./components/WorkspaceConfigsModal').then((m) => ({ default: m.WorkspaceConfigsModal })),
);
import type {
  Alarm,
  AuthStatus,
  AutomationExecutionRecord,
  AutomationRule,
  Crosspoint,
  DeviceSummary,
  IntercomPanelState,
  LoginResponse,
  MediaRecorderState,
  Parameter,
  ParameterChangedEvent,
  PortLabelMode,
  ResolvedPortLabel,
  RouterConfigurationSnapshot,
  RouterPort,
  RoutingSalvo,
  SendUmdRequest,
  SetPortLabelRequest,
  SetSerialDirectionRequest,
  SetSignalStateRequest,
  SetTakeModeRequest,
  SignalEssence,
  SwitcherState,
  UmdUpdate,
  UpsertAutomationRuleRequest,
  UpsertDeviceRequest,
  UpsertPortLabelConfigRequest,
  UpsertSalvoRequest,
} from './types/broadcast';

function upsertAlarmList(current: Alarm[], incoming: Alarm): Alarm[] {
  const next = current.filter((a) => a.id !== incoming.id);
  next.unshift(incoming);
  next.sort((a, b) => new Date(b.raisedAt).getTime() - new Date(a.raisedAt).getTime());
  return next;
}

function upsertUmdList(current: UmdUpdate[], incoming: UmdUpdate): UmdUpdate[] {
  const next = current.filter(
    (entry) => !(entry.screen === incoming.screen && entry.index === incoming.index),
  );
  next.push(incoming);
  next.sort((a, b) => (a.screen !== b.screen ? a.screen - b.screen : a.index - b.index));
  return next;
}

export function App() {
  const [devices, setDevices] = useState<DeviceSummary[]>([]);
  const [selectedDeviceId, setSelectedDeviceId] = useState<string | null>(null);
  const [parametersByDevice, setParametersByDevice] = useState<Record<string, Parameter[]>>({});
  const [portsByDevice, setPortsByDevice] = useState<Record<string, RouterPort[]>>({});
  const [crosspointsByDevice, setCrosspointsByDevice] = useState<Record<string, Crosspoint[]>>({});
  const [routerConfigByDevice, setRouterConfigByDevice] = useState<Record<string, RouterConfigurationSnapshot>>({});
  const [resolvedPortLabelsByDevice, setResolvedPortLabelsByDevice] = useState<Record<string, ResolvedPortLabel[]>>({});
  const [talliesByDevice, setTalliesByDevice] = useState<Record<string, UmdUpdate[]>>({});
  const [switcherByDevice, setSwitcherByDevice] = useState<Record<string, SwitcherState>>({});
  const [recorderByDevice, setRecorderByDevice] = useState<Record<string, MediaRecorderState>>({});
  const [intercomByDevice, setIntercomByDevice] = useState<Record<string, IntercomPanelState>>({});
  const [signalEssencesByDevice, setSignalEssencesByDevice] = useState<Record<string, SignalEssence[]>>({});
  const [signalEssenceSeq, setSignalEssenceSeq] = useState(0);
  const [telemetryCacheVersion, setTelemetryCacheVersion] = useState(0);
  const [salvos, setSalvos] = useState<RoutingSalvo[]>([]);
  const [automationRules, setAutomationRules] = useState<AutomationRule[]>([]);
  const [automationExecutions, setAutomationExecutions] = useState<AutomationExecutionRecord[]>([]);
  const [alarms, setAlarms] = useState<Alarm[]>([]);
  const [loading, setLoading] = useState(false);
  const [polling, setPolling] = useState(false);
  const [globalError, setGlobalError] = useState<string | null>(null);
  const [panelError, setPanelError] = useState<string | null>(null);
  const [manageOpen, setManageOpen] = useState(false);
  const [workspacesOpen, setWorkspacesOpen] = useState(false);
  const [labOpen, setLabOpen] = useState(false);
  const [labAvailable, setLabAvailable] = useState(false);
  const [loginOpen, setLoginOpen] = useState(false);
  const [authStatus, setAuthStatus] = useState<AuthStatus | null>(null);
  const [authToken, setAuthTokenState] = useState<string | null>(() => getAuthToken());
  const urlParams = useMemo(() => new URLSearchParams(window.location.search), []);
  const isSimulatorsPopOut = urlParams.get('view') === 'simulators';
  const [simulatorBenchDeviceId, setSimulatorBenchDeviceId] = useState<string | null>(
    () => urlParams.get('device'),
  );

  const DEFAULT_OPS_PANEL_ORDER = useMemo(
    () => [
      'telemetry',
      'charts',
      'router',
      'videohubSetup',
      'salvos',
      'tielines',
      'recorder',
      'tally',
      'intercom',
      'customPanels',
      'alarms',
    ],
    [],
  );

  const [opsPanelOrder, setOpsPanelOrder] = useState<string[]>(() => {
    try {
      const raw = window.localStorage.getItem('bm.ops.panelOrder');
      return raw ? (JSON.parse(raw) as string[]) : [];
    } catch {
      return [];
    }
  });

  const [opsCollapsed, setOpsCollapsed] = useState<Record<string, boolean>>(() => {
    try {
      const raw = window.localStorage.getItem('bm.ops.collapsedPanels');
      return raw ? (JSON.parse(raw) as Record<string, boolean>) : {};
    } catch {
      return {};
    }
  });

  const toggleOpsPanelCollapsed = useCallback((panelId: string) => {
    setOpsCollapsed((prev) => {
      const next = { ...prev, [panelId]: !prev[panelId] };
      try {
        window.localStorage.setItem('bm.ops.collapsedPanels', JSON.stringify(next));
      } catch {
        // ignore storage errors
      }
      return next;
    });
  }, []);

  const persistOpsOrder = useCallback((nextOrder: string[]) => {
    setOpsPanelOrder(nextOrder);
    try {
      window.localStorage.setItem('bm.ops.panelOrder', JSON.stringify(nextOrder));
    } catch {
      // ignore storage errors
    }
  }, []);
  type WorkspaceView = 'operations' | 'topology' | 'studio' | 'panels' | 'simulators' | 'automation' | 'notifications' | 'audit' | 'mcr-wall';
  const [activeView, setActiveView] = useState<WorkspaceView>(() => {
    if (isSimulatorsPopOut) return 'simulators';
    try {
      const saved = window.localStorage.getItem('bm_active_view');
      const allowed: Set<string> = new Set([
        'operations',
        'topology',
        'studio',
        'panels',
        'simulators',
        'automation',
        'notifications',
        'audit',
      ]);
      if (saved && allowed.has(saved)) {
        return saved as WorkspaceView;
      }
    } catch {
      // Ignore storage errors.
    }
    return 'operations';
  });

  useEffect(() => {
    if (isSimulatorsPopOut || activeView === 'mcr-wall') return;
    try {
      window.localStorage.setItem('bm_active_view', activeView);
    } catch {
      // Ignore storage errors.
    }
  }, [activeView, isSimulatorsPopOut]);
  const [latestParameterEvent, setLatestParameterEvent] = useState<ParameterChangedEvent | null>(null);
  const [alarmEventSeq, setAlarmEventSeq] = useState(0);
  const [topologyUpdateSeq, setTopologyUpdateSeq] = useState(0);

  const loadAutomationData = useCallback(async () => {
    try {
      const [rules, execs] = await Promise.all([
        apiClient.getAutomationRules(),
        apiClient.getAutomationExecutions(undefined, 100),
      ]);
      setAutomationRules(rules);
      setAutomationExecutions(execs);
    } catch {
      // Keep existing state on transient errors.
    }
  }, []);

  const loadSnapshot = useCallback(async () => {
    setLoading(true);
    setGlobalError(null);
    try {
      const [fetchedDevices, fetchedAlarms, fetchedSalvos] = await Promise.all([
        apiClient.getDevices(),
        apiClient.getAlarms(),
        apiClient.getSalvos(),
      ]);
      setDevices(fetchedDevices);
      setAlarms(fetchedAlarms);
      setSalvos(fetchedSalvos);
      void loadAutomationData();
      setSelectedDeviceId((prev) => {
        if (prev && fetchedDevices.some((d) => d.id === prev)) {
          return prev;
        }
        return fetchedDevices[0]?.id ?? null;
      });
      void apiClient
        .getLabScenarios()
        .then(() => setLabAvailable(true))
        .catch(() => setLabAvailable(false));
    } catch (err) {
      setGlobalError(err instanceof Error ? err.message : String(err));
    } finally {
      setLoading(false);
    }
  }, []);

  const selectedDevice = useMemo(
    () => devices.find((d) => d.id === selectedDeviceId) ?? null,
    [devices, selectedDeviceId],
  );

  const loadDeviceDetails = useCallback(async (device: DeviceSummary) => {
    setPanelError(null);
    try {
      const params = await apiClient.getParameters(device.id);
      setParametersByDevice((prev) => ({ ...prev, [device.id]: params }));

      if (device.capabilities.includes('RouterControl')) {
        const [ports, crosspoints] = await Promise.all([
          apiClient.getPorts(device.id),
          apiClient.getCrosspoints(device.id),
        ]);
        setPortsByDevice((prev) => ({ ...prev, [device.id]: ports }));
        setCrosspointsByDevice((prev) => ({ ...prev, [device.id]: crosspoints }));
      }

      if (device.capabilities.includes('RouterConfigurationControl')) {
        const routerCfg = await apiClient.getRouterConfig(device.id);
        setRouterConfigByDevice((prev) => ({ ...prev, [device.id]: routerCfg }));
      }

      if (device.capabilities.includes('TallyDisplay')) {
        const displays = await apiClient.getTallies(device.id);
        setTalliesByDevice((prev) => ({ ...prev, [device.id]: displays }));
      }

      if (device.capabilities.includes('MediaRecorderControl')) {
        const recState = await apiClient.getMediaRecorderState(device.id);
        setRecorderByDevice((prev) => ({ ...prev, [device.id]: recState }));
      }

      if (device.capabilities.includes('IntercomPanelControl')) {
        const intercomState = await apiClient.getIntercomState(device.id);
        setIntercomByDevice((prev) => ({ ...prev, [device.id]: intercomState }));
      }
    } catch (err) {
      setPanelError(err instanceof Error ? err.message : String(err));
    }
  }, []);

  useEffect(() => {
    void apiClient
      .getAuthMe()
      .then((status) => {
        setAuthStatus(status);
        if (status.authEnabled && !status.authenticated) {
          setLoginOpen(true);
        } else {
          void loadSnapshot();
        }
      })
      .catch(() => {
        void loadSnapshot();
      });
  }, [loadSnapshot]);

  const loadTopologyLiveState = useCallback(async (topologyId?: string) => {
    try {
      const live = await apiClient.getTopologyLiveState(topologyId);
      setPortsByDevice((prev) => ({ ...prev, ...live.portsByDevice }));
      setCrosspointsByDevice((prev) => ({ ...prev, ...live.crosspointsByDevice }));
      setTalliesByDevice((prev) => ({ ...prev, ...live.talliesByDevice }));
      setParametersByDevice((prev) => ({ ...prev, ...live.parametersByDevice }));
      if (live.routerConfigsByDevice) {
        setRouterConfigByDevice((prev) => ({ ...prev, ...live.routerConfigsByDevice }));
      }
      if (live.resolvedPortLabelsByDevice) {
        setResolvedPortLabelsByDevice(live.resolvedPortLabelsByDevice);
      }
      if (live.signalEssencesByDevice) {
        setSignalEssencesByDevice(live.signalEssencesByDevice);
      }
      return;
    } catch {
      // Fall back to per-device REST endpoints (e.g. if an older API instance is running).
    }

    const routerDevices = devices.filter((d) => d.capabilities.includes('RouterControl'));
    const tallyDevices = devices.filter((d) => d.capabilities.includes('TallyDisplay'));

    await Promise.allSettled([
      ...routerDevices.map(async (d) => {
        const [ports, crosspoints] = await Promise.all([
          apiClient.getPorts(d.id),
          apiClient.getCrosspoints(d.id),
        ]);
        setPortsByDevice((prev) => ({ ...prev, [d.id]: ports }));
        setCrosspointsByDevice((prev) => ({ ...prev, [d.id]: crosspoints }));
      }),
      ...tallyDevices.map(async (d) => {
        const displays = await apiClient.getTallies(d.id);
        setTalliesByDevice((prev) => ({ ...prev, [d.id]: displays }));
      }),
    ]);
  }, [devices]);

  const hydrateStudioState = useCallback(async () => {
    await loadTopologyLiveState();
    const switcherDevices = devices.filter((d) => d.capabilities.includes('SwitcherControl'));
    const intercomDevices = devices.filter((d) => d.capabilities.includes('IntercomPanelControl'));
    await Promise.allSettled([
      ...switcherDevices.map(async (d) => {
        const sw = await apiClient.getSwitcherState(d.id);
        setSwitcherByDevice((prev) => ({ ...prev, [d.id]: sw }));
      }),
      ...intercomDevices.map(async (d) => {
        const ic = await apiClient.getIntercomState(d.id);
        setIntercomByDevice((prev) => ({ ...prev, [d.id]: ic }));
      }),
    ]);
  }, [devices, loadTopologyLiveState]);

  useEffect(() => {
    if (activeView === 'topology' && devices.length > 0) {
      void loadTopologyLiveState();
    } else if (activeView === 'studio' && devices.length > 0) {
      void hydrateStudioState();
    }
  }, [activeView, devices.length, loadTopologyLiveState, hydrateStudioState]);

  useEffect(() => {
    if (selectedDevice) {
      void loadDeviceDetails(selectedDevice);
    }
  }, [selectedDevice, loadDeviceDetails]);

  const hub = useMonitoringHub({
    onParameterChanged: (event) => {
      setLatestParameterEvent(event);
      setParametersByDevice((prev) => {
        const current = prev[event.deviceId] ?? [];
        const next = current.filter((p) => p.id !== event.parameter.id);
        next.push(event.parameter);
        next.sort((a, b) => a.id.localeCompare(b.id));
        return { ...prev, [event.deviceId]: next };
      });
      if (event.parameter.portIndex !== null && event.parameter.portIndex !== undefined) {
        setTelemetryCacheVersion((n) => n + 1);
      }
    },
    onAlarmRaised: (event) => {
      setAlarms((prev) => upsertAlarmList(prev, event.alarm));
      setAlarmEventSeq((n) => n + 1);
      void apiClient
        .getTopologyLiveState()
        .then((live) => {
          if (live.resolvedPortLabelsByDevice) {
            setResolvedPortLabelsByDevice(live.resolvedPortLabelsByDevice);
          }
        })
        .catch(() => {});
    },
    onAlarmCleared: (event) => {
      setAlarms((prev) => upsertAlarmList(prev, event.alarm));
      setAlarmEventSeq((n) => n + 1);
      void apiClient
        .getTopologyLiveState()
        .then((live) => {
          if (live.resolvedPortLabelsByDevice) {
            setResolvedPortLabelsByDevice(live.resolvedPortLabelsByDevice);
          }
        })
        .catch(() => {});
    },
    onAlarmAcknowledged: (alarm) => {
      setAlarms((prev) => upsertAlarmList(prev, alarm));
      setAlarmEventSeq((n) => n + 1);
    },
    onCrosspointChanged: (event) => {
      setCrosspointsByDevice((prev) => {
        const current = prev[event.deviceId] ?? [];
        const next = current.filter(
          (c) =>
            !(
              c.level.toLowerCase() === event.crosspoint.level.toLowerCase() &&
              c.destinationIndex === event.crosspoint.destinationIndex
            ),
        );
        next.push(event.crosspoint);
        next.sort((a, b) => {
          const levelCmp = a.level.localeCompare(b.level);
          return levelCmp !== 0 ? levelCmp : a.destinationIndex - b.destinationIndex;
        });
        return { ...prev, [event.deviceId]: next };
      });
      setTelemetryCacheVersion((n) => n + 1);
      void apiClient
        .getTopologyLiveState()
        .then((live) => {
          if (live.resolvedPortLabelsByDevice) {
            setResolvedPortLabelsByDevice(live.resolvedPortLabelsByDevice);
          }
        })
        .catch(() => {});
    },
    onRouterInventoryChanged: (event) => {
      setPortsByDevice((prev) => ({ ...prev, [event.deviceId]: event.ports }));
    },
    onRouterConfigurationChanged: (event) => {
      setRouterConfigByDevice((prev) => ({ ...prev, [event.deviceId]: event.configuration }));
    },
    onTallyChanged: (event) => {
      setTalliesByDevice((prev) => ({
        ...prev,
        [event.deviceId]: upsertUmdList(prev[event.deviceId] ?? [], event.update),
      }));
    },
    onConnectionStateChanged: (event) => {
      setDevices((prev) =>
        prev.map((d) =>
          d.id === event.deviceId ? { ...d, connectionState: event.currentState } : d,
        ),
      );
      void apiClient
        .getTopologyLiveState()
        .then((live) => {
          if (live.resolvedPortLabelsByDevice) {
            setResolvedPortLabelsByDevice(live.resolvedPortLabelsByDevice);
          }
        })
        .catch(() => {});
    },
    onTopologyUpdated: () => {
      setTopologyUpdateSeq((n) => n + 1);
    },
    onSwitcherStateChanged: (event) => {
      setSwitcherByDevice((prev) => ({ ...prev, [event.deviceId]: event.state }));
    },
    onMediaRecorderStateChanged: (event) => {
      setRecorderByDevice((prev) => ({ ...prev, [event.deviceId]: event.state }));
    },
    onIntercomStateChanged: (event) => {
      setIntercomByDevice((prev) => ({ ...prev, [event.deviceId]: event.state }));
    },
    onSignalEssenceChanged: (event) => {
      setSignalEssencesByDevice((prev) => {
        const current = prev[event.deviceId] ?? [];
        const next = current.filter((e) => e.sourcePortIndex !== event.essence.sourcePortIndex);
        next.push(event.essence);
        next.sort((a, b) => a.sourcePortIndex - b.sourcePortIndex);
        return { ...prev, [event.deviceId]: next };
      });
      setSignalEssenceSeq((n) => n + 1);
      setTelemetryCacheVersion((n) => n + 1);
    },
    onAutomationRuleTriggered: (event) => {
      setAutomationExecutions((prev) => {
        const next = [event.execution, ...prev.filter((e) => e.id !== event.execution.id)];
        return next.slice(0, 100);
      });
    },
    onPortLabelChanged: () => {
      setTelemetryCacheVersion((n) => n + 1);
      void apiClient
        .getTopologyLiveState()
        .then((live) => {
          if (live.resolvedPortLabelsByDevice) {
            setResolvedPortLabelsByDevice(live.resolvedPortLabelsByDevice);
          }
        })
        .catch(() => {});
    },
    onReconnected: () => {
      void loadSnapshot();
      if (activeView === 'topology') {
        void loadTopologyLiveState();
      } else if (activeView === 'studio') {
        void hydrateStudioState();
      } else if (selectedDevice) {
        void loadDeviceDetails(selectedDevice);
      }
    },
  }, authToken);

  const handleAuthenticated = (login: LoginResponse) => {
    setAuthTokenState(login.token);
    setAuthStatus({
      authEnabled: true,
      authenticated: true,
      username: login.username,
      role: login.role,
    });
    setLoginOpen(false);
    void loadSnapshot();
  };

  const handleLogout = () => {
    setAuthToken(null);
    setAuthTokenState(null);
    setAuthStatus({
      authEnabled: true,
      authenticated: false,
      username: null,
      role: null,
    });
    setDevices([]);
    setAlarms([]);
    setSalvos([]);
    setLoginOpen(true);
  };

  const handleCreateDevice = async (request: UpsertDeviceRequest) => {
    const created = await apiClient.upsertDevice(request);
    setDevices((prev) => {
      const next = prev.filter((d) => d.id !== created.id);
      next.push(created);
      next.sort((a, b) => a.name.localeCompare(b.name));
      return next;
    });
    setSelectedDeviceId(created.id);
  };

  const handleDeleteDevice = useCallback(
    async (deviceId: string) => {
      try {
        await apiClient.deleteDeviceConfig(deviceId);
      } catch (err) {
        if (!(err instanceof ApiError && err.status === 404)) {
          throw err;
        }
      }
      try {
        await apiClient.deleteDevice(deviceId);
      } catch (err) {
        if (!(err instanceof ApiError && err.status === 404)) {
          throw err;
        }
      }
      setDevices((prev) => {
        const remaining = prev.filter((d) => d.id !== deviceId);
        setSelectedDeviceId((curr) => (curr === deviceId ? remaining[0]?.id ?? null : curr));
        return remaining;
      });
      await loadTopologyLiveState();
    },
    [loadTopologyLiveState],
  );

  const handlePollNow = async () => {
    if (!selectedDevice) return;
    setPolling(true);
    setPanelError(null);
    try {
      const polled = await apiClient.getParameters(selectedDevice.id, true);
      setParametersByDevice((prev) => ({ ...prev, [selectedDevice.id]: polled }));
    } catch (err) {
      setPanelError(err instanceof Error ? err.message : String(err));
    } finally {
      setPolling(false);
    }
  };

  const handleRouteForDevice = useCallback(
    async (
      deviceId: string,
      destinationIndex: number,
      sourceIndex: number,
      level: string,
    ) => {
      const updated = await apiClient.routeCrosspoint(
        deviceId,
        destinationIndex,
        sourceIndex,
        level,
      );
      setCrosspointsByDevice((prev) => {
        const current = prev[deviceId] ?? [];
        const next = current.filter(
          (c) =>
            !(
              c.level.toLowerCase() === updated.level.toLowerCase() &&
              c.destinationIndex === updated.destinationIndex
            ),
        );
        next.push(updated);
        next.sort((a, b) => a.destinationIndex - b.destinationIndex);
        return { ...prev, [deviceId]: next };
      });
    },
    [],
  );

  const handleRoute = async (
    destinationIndex: number,
    sourceIndex: number,
    level: string,
  ) => {
    if (!selectedDevice) return;
    await handleRouteForDevice(selectedDevice.id, destinationIndex, sourceIndex, level);
  };

  const handleToggleLockForDevice = useCallback(
    async (
      deviceId: string,
      destinationIndex: number,
      isLocked: boolean,
      level: string,
      forceUnlock = false,
    ) => {
      const updated = await apiClient.setOutputLock(
        deviceId,
        destinationIndex,
        isLocked,
        level,
        forceUnlock,
      );
      setCrosspointsByDevice((prev) => {
        const current = prev[deviceId] ?? [];
        const next = current.filter(
          (c) =>
            !(
              c.level.toLowerCase() === updated.level.toLowerCase() &&
              c.destinationIndex === updated.destinationIndex
            ),
        );
        next.push(updated);
        next.sort((a, b) => a.destinationIndex - b.destinationIndex);
        return { ...prev, [deviceId]: next };
      });
      setPortsByDevice((prev) => ({
        ...prev,
        [deviceId]: (prev[deviceId] ?? []).map((p) =>
          p.direction === 'Output' &&
          p.index === destinationIndex &&
          (!p.level || p.level.toLowerCase() === level.toLowerCase())
            ? {
                ...p,
                isLocked: updated.isLocked,
                lockOwnership: updated.lockOwnership,
              }
            : p,
        ),
      }));
    },
    [],
  );

  const handleToggleLock = async (
    destinationIndex: number,
    isLocked: boolean,
    level: string,
    forceUnlock = false,
  ) => {
    if (!selectedDevice) return;
    await handleToggleLockForDevice(selectedDevice.id, destinationIndex, isLocked, level, forceUnlock);
  };

  const handleSetPortLabelForDevice = useCallback(
    async (deviceId: string, payload: SetPortLabelRequest) => {
      await apiClient.setPortLabel(deviceId, payload);
      const ports = await apiClient.getPorts(deviceId);
      setPortsByDevice((prev) => ({ ...prev, [deviceId]: ports }));
    },
    [],
  );

  const handleConfigurePortLabelForDevice = useCallback(
    async (deviceId: string, payload: UpsertPortLabelConfigRequest) => {
      await apiClient.upsertPortLabel(deviceId, payload);
      const live = await apiClient.getTopologyLiveState();
      if (live.portsByDevice[deviceId]) {
        setPortsByDevice((prev) => ({ ...prev, [deviceId]: live.portsByDevice[deviceId] }));
      }
      if (live.resolvedPortLabelsByDevice) {
        setResolvedPortLabelsByDevice(live.resolvedPortLabelsByDevice);
      }
    },
    [],
  );

  const handleQuickConfigurePortLabel = useCallback(
    async (
      deviceId: string,
      info: {
        direction: 'Input' | 'Output';
        portIndex: number;
        level: string;
        fixedLabel: string | null;
        mode: PortLabelMode;
        syncToHardware?: boolean;
      },
    ) => {
      await handleConfigurePortLabelForDevice(deviceId, {
        direction: info.direction,
        portIndex: info.portIndex,
        level: info.level,
        fixedLabel: info.fixedLabel,
        mode: info.mode,
        syncToHardware: info.syncToHardware,
      });
    },
    [handleConfigurePortLabelForDevice],
  );

  const handleSetTakeModeForDevice = useCallback(
    async (deviceId: string, payload: SetTakeModeRequest) => {
      const updated = await apiClient.setTakeMode(deviceId, payload);
      setRouterConfigByDevice((prev) => ({ ...prev, [deviceId]: updated }));
    },
    [],
  );

  const handleSetPortLabel = async (payload: SetPortLabelRequest) => {
    if (!selectedDevice) return;
    await handleSetPortLabelForDevice(selectedDevice.id, payload);
  };

  const handleSetTakeMode = async (payload: SetTakeModeRequest) => {
    if (!selectedDevice) return;
    await handleSetTakeModeForDevice(selectedDevice.id, payload);
  };

  const handleSetSerialDirection = async (payload: SetSerialDirectionRequest) => {
    if (!selectedDevice) return;
    const updated = await apiClient.setSerialDirection(selectedDevice.id, payload);
    setRouterConfigByDevice((prev) => ({ ...prev, [selectedDevice.id]: updated }));
  };

  const handleRefreshRouterConfig = async () => {
    if (!selectedDevice) return;
    const cfg = await apiClient.getRouterConfig(selectedDevice.id);
    setRouterConfigByDevice((prev) => ({ ...prev, [selectedDevice.id]: cfg }));
  };

  const handleOpenVideohubSetup = useCallback((deviceId: string) => {
    setSelectedDeviceId(deviceId);
    setActiveView('operations');
    window.setTimeout(() => {
      document.getElementById('videohub-setup-panel')?.scrollIntoView({
        behavior: 'smooth',
        block: 'start',
      });
    }, 80);
  }, []);

  const handleSaveSalvo = async (id: string | null, payload: UpsertSalvoRequest) => {
    const saved = id
      ? await apiClient.updateSalvo(id, payload)
      : await apiClient.createSalvo(payload);
    setSalvos((prev) => {
      const next = prev.filter((s) => s.id !== saved.id);
      next.push(saved);
      next.sort((a, b) => a.name.localeCompare(b.name));
      return next;
    });
  };

  const handleDeleteSalvo = async (salvoId: string) => {
    await apiClient.deleteSalvo(salvoId);
    setSalvos((prev) => prev.filter((s) => s.id !== salvoId));
  };

  const handleExecuteSalvo = async (salvoId: string) => {
    const result = await apiClient.executeSalvo(salvoId);
    if (selectedDevice?.capabilities.includes('RouterControl')) {
      const crosspoints = await apiClient.getCrosspoints(selectedDevice.id);
      setCrosspointsByDevice((prev) => ({ ...prev, [selectedDevice.id]: crosspoints }));
    }
    return result;
  };

  const handleSendTallyForDevice = useCallback(
    async (deviceId: string, payload: SendUmdRequest) => {
      const sent = await apiClient.sendTally(deviceId, payload);
      setTalliesByDevice((prev) => ({
        ...prev,
        [deviceId]: upsertUmdList(prev[deviceId] ?? [], sent),
      }));
    },
    [],
  );

  const handleSendTally = async (payload: SendUmdRequest) => {
    if (!selectedDevice) return;
    await handleSendTallyForDevice(selectedDevice.id, payload);
  };

  const handleSwitcherPreview = useCallback(async (deviceId: string, sourceIndex: number) => {
    const updated = await apiClient.selectSwitcherPreview(deviceId, sourceIndex);
    setSwitcherByDevice((prev) => ({ ...prev, [deviceId]: updated }));
  }, []);

  const handleSwitcherProgram = useCallback(async (deviceId: string, sourceIndex: number) => {
    const updated = await apiClient.selectSwitcherProgram(deviceId, sourceIndex);
    setSwitcherByDevice((prev) => ({ ...prev, [deviceId]: updated }));
  }, []);

  const handleSwitcherCut = useCallback(async (deviceId: string) => {
    const updated = await apiClient.cutSwitcher(deviceId);
    setSwitcherByDevice((prev) => ({ ...prev, [deviceId]: updated }));
  }, []);

  const handleSetSignalState = useCallback(async (deviceId: string, payload: SetSignalStateRequest) => {
    const updated = await apiClient.setDeviceSignalState(deviceId, payload);
    setSignalEssencesByDevice((prev) => {
      const current = prev[deviceId] ?? [];
      const next = current.filter((e) => e.sourcePortIndex !== updated.sourcePortIndex);
      next.push(updated);
      next.sort((a, b) => a.sourcePortIndex - b.sourcePortIndex);
      return { ...prev, [deviceId]: next };
    });
    setSignalEssenceSeq((n) => n + 1);
  }, []);

  const handleCreateDemoSwitcher = useCallback(async () => {
    const firstTally = devices.find((d) => d.capabilities.includes('TallyDisplay'));
    const settingsJson = firstTally
      ? JSON.stringify({ linkedTallyDeviceId: firstTally.id, tallyScreen: '0' })
      : undefined;
    await apiClient.createDeviceConfig({
      id: 'sim-mixer-1',
      name: 'Studio Vision Mixer',
      driverType: 'SimulatedSwitcher',
      host: 'simulated',
      port: 0,
      enabled: true,
      settingsJson: settingsJson ?? null,
      blueprintId: 'virtual-vision-mixer',
    });
    await loadSnapshot();
    const sw = await apiClient.getSwitcherState('sim-mixer-1');
    setSwitcherByDevice((prev) => ({ ...prev, ['sim-mixer-1']: sw }));
  }, [devices, loadSnapshot]);

  const handleAcknowledge = async (alarmId: string) => {
    const acked = await apiClient.acknowledgeAlarm(alarmId, 'operator');
    setAlarms((prev) => upsertAlarmList(prev, acked));
  };

  const handleSaveAutomationRule = async (id: string | null, payload: UpsertAutomationRuleRequest) => {
    const saved = id
      ? await apiClient.updateAutomationRule(id, payload)
      : await apiClient.createAutomationRule(payload);
    setAutomationRules((prev) => {
      const next = prev.filter((r) => r.id !== saved.id);
      next.push(saved);
      next.sort((a, b) => a.name.localeCompare(b.name));
      return next;
    });
  };

  const handleDeleteAutomationRule = async (ruleId: string) => {
    await apiClient.deleteAutomationRule(ruleId);
    setAutomationRules((prev) => prev.filter((r) => r.id !== ruleId));
  };

  const handleTestAutomationRule = async (ruleId: string, dryRun: boolean) => {
    const result = await apiClient.testAutomationRule(ruleId, dryRun);
    if (!dryRun) {
      await loadAutomationData();
    }
    return result;
  };

  const activeAlarmsCount = alarms.filter((a) => a.state === 'Active').length;
  const criticalAlarmsCount = alarms.filter(
    (a) => a.state === 'Active' && a.severity === 'Critical',
  ).length;

  const handleOpenSimulatorBench = useCallback((deviceId: string) => {
    setSimulatorBenchDeviceId(deviceId);
    setActiveView('simulators');
  }, []);

  if (isSimulatorsPopOut) {
    return (
      <div className="app-shell">
        <Suspense fallback={<div className="panel lazy-fallback">Loading Simulator Bench…</div>}>
          <SimulatorBenchView
            authStatus={authStatus}
            initialDeviceId={simulatorBenchDeviceId}
            popOutMode
            onExitPopOut={() => {
              window.location.href = window.location.pathname;
            }}
          />
        </Suspense>
      </div>
    );
  }

  return (
    <div className="app-shell">
      {activeView === 'mcr-wall' && (
        <Suspense fallback={<div className="panel lazy-fallback">Loading MCR Wall…</div>}>
          <McrWallView
            devices={devices}
            alarms={alarms}
            portsByDevice={portsByDevice}
            crosspointsByDevice={crosspointsByDevice}
            talliesByDevice={talliesByDevice}
            parametersByDevice={parametersByDevice}
            routerConfigsByDevice={routerConfigByDevice}
            switcherByDevice={switcherByDevice}
            signalEssencesByDevice={signalEssencesByDevice}
            resolvedPortLabelsByDevice={resolvedPortLabelsByDevice}
            topologyUpdateSeq={topologyUpdateSeq}
            signalEssenceSeq={signalEssenceSeq}
            alarmEventSeq={alarmEventSeq}
            onHydrateLiveState={hydrateStudioState}
            onExit={() => setActiveView('operations')}
          />
        </Suspense>
      )}

      <StatusBar
        hubStatus={hub.status}
        lastEventAt={hub.lastEventAt}
        lastError={hub.lastError}
        activeAlarmsCount={activeAlarmsCount}
        criticalAlarmsCount={criticalAlarmsCount}
        loading={loading}
        authStatus={authStatus}
        labAvailable={labAvailable}
        onOpenLab={() => setLabOpen(true)}
        onOpenWorkspaces={() => setWorkspacesOpen(true)}
        onOpenMcrWall={() => setActiveView('mcr-wall')}
        onRefresh={() => void loadSnapshot()}
        onOpenLogin={() => setLoginOpen(true)}
        onLogout={handleLogout}
      />

      {globalError && <div className="banner-error">{globalError}</div>}

      <nav className="view-nav" aria-label="Workspace views">
        <button
          type="button"
          className={`btn btn-sm ${activeView === 'operations' ? 'btn-primary' : 'btn-secondary'}`}
          onClick={() => setActiveView('operations')}
        >
          Operations
        </button>
        <button
          type="button"
          className={`btn btn-sm ${activeView === 'topology' ? 'btn-primary' : 'btn-secondary'}`}
          onClick={() => setActiveView('topology')}
        >
          Signal Flow
        </button>
        <button
          type="button"
          className={`btn btn-sm ${activeView === 'studio' ? 'btn-primary' : 'btn-secondary'}`}
          onClick={() => setActiveView('studio')}
        >
          Virtual Studio
        </button>
        <button
          type="button"
          className={`btn btn-sm ${activeView === 'panels' ? 'btn-primary' : 'btn-secondary'}`}
          onClick={() => setActiveView('panels')}
        >
          Paneles
        </button>
        <button
          type="button"
          className={`btn btn-sm ${activeView === 'simulators' ? 'btn-primary' : 'btn-secondary'}`}
          onClick={() => setActiveView('simulators')}
        >
          Simulator Bench
        </button>
        <button
          type="button"
          className={`btn btn-sm ${activeView === 'automation' ? 'btn-primary' : 'btn-secondary'}`}
          onClick={() => setActiveView('automation')}
        >
          Automation
        </button>
        <button
          type="button"
          className={`btn btn-sm ${activeView === 'notifications' ? 'btn-primary' : 'btn-secondary'}`}
          onClick={() => setActiveView('notifications')}
        >
          Notifications
        </button>
        <button
          type="button"
          className={`btn btn-sm ${activeView === 'audit' ? 'btn-primary' : 'btn-secondary'}`}
          onClick={() => setActiveView('audit')}
        >
          Audit Log
        </button>
      </nav>

      {activeView === 'panels' ? (
        <main className="topology-main">
          <Suspense fallback={<div className="panel lazy-fallback">Cargando Paneles Personalizados…</div>}>
            <CustomPanelsView
              authStatus={authStatus}
              runtime={{
                devices,
                parametersByDevice,
                alarms,
                portsByDevice,
                crosspointsByDevice,
                salvos,
                canOperate: !authStatus?.authEnabled || authStatus.role !== 'Viewer',
                onNavigate: (target) => {
                  if (target.deviceId) setSelectedDeviceId(target.deviceId);
                  if (
                    target.view === 'operations' ||
                    target.view === 'topology' ||
                    target.view === 'panels'
                  ) {
                    setActiveView(target.view);
                  }
                },
              }}
            />
          </Suspense>
        </main>
      ) : activeView === 'simulators' ? (
        <main className="topology-main">
          <Suspense fallback={<div className="panel lazy-fallback">Loading Simulator Bench…</div>}>
            <SimulatorBenchView
              authStatus={authStatus}
              initialDeviceId={simulatorBenchDeviceId}
            />
          </Suspense>
        </main>
      ) : activeView === 'automation' ? (
        <main className="topology-main">
          <Suspense fallback={<div className="panel lazy-fallback">Loading Automation…</div>}>
            <AutomationRulesPanel
              devices={devices}
              salvos={salvos}
              rules={automationRules}
              executions={automationExecutions}
              authStatus={authStatus}
              onSaveRule={handleSaveAutomationRule}
              onDeleteRule={handleDeleteAutomationRule}
              onTestRule={handleTestAutomationRule}
              onRefresh={loadAutomationData}
            />
          </Suspense>
        </main>
      ) : activeView === 'notifications' ? (
        <main className="topology-main">
          <Suspense fallback={<div className="panel lazy-fallback">Loading Notifications…</div>}>
            <NotificationsPanel authStatus={authStatus} />
          </Suspense>
        </main>
      ) : activeView === 'audit' ? (
        <main className="topology-main">
          <Suspense fallback={<div className="panel lazy-fallback">Loading Audit Log…</div>}>
            <AuditLogPanel />
          </Suspense>
        </main>
      ) : activeView === 'studio' ? (
        <main className="topology-main">
          <Suspense fallback={<div className="panel lazy-fallback">Loading Virtual Studio…</div>}>
            <VirtualStudioView
              devices={devices}
              portsByDevice={portsByDevice}
              crosspointsByDevice={crosspointsByDevice}
              talliesByDevice={talliesByDevice}
              switcherByDevice={switcherByDevice}
              intercomByDevice={intercomByDevice}
              signalEssencesByDevice={signalEssencesByDevice}
              resolvedPortLabelsByDevice={resolvedPortLabelsByDevice}
              salvos={salvos}
              authStatus={authStatus}
              onHydrate={hydrateStudioState}
              onRoute={handleRouteForDevice}
              onToggleLock={handleToggleLockForDevice}
              onExecuteSalvo={handleExecuteSalvo}
              onSendTally={handleSendTallyForDevice}
              onSelectPreview={handleSwitcherPreview}
              onSelectProgram={handleSwitcherProgram}
              onCut={handleSwitcherCut}
              onCreateDemoSwitcher={handleCreateDemoSwitcher}
              onIntercomStateChange={(deviceId, next) =>
                setIntercomByDevice((prev) => ({ ...prev, [deviceId]: next }))
              }
            />
          </Suspense>
        </main>
      ) : activeView === 'topology' ? (
        <main className="topology-main">
          <Suspense fallback={<div className="panel lazy-fallback">Loading Signal Flow…</div>}>
            <TopologyView
              devices={devices}
              alarms={alarms}
              portsByDevice={portsByDevice}
              crosspointsByDevice={crosspointsByDevice}
              talliesByDevice={talliesByDevice}
              parametersByDevice={parametersByDevice}
              routerConfigsByDevice={routerConfigByDevice}
              resolvedPortLabelsByDevice={resolvedPortLabelsByDevice}
              signalEssencesByDevice={signalEssencesByDevice}
              authStatus={authStatus}
              topologyUpdateSeq={topologyUpdateSeq}
              signalEssenceSeq={signalEssenceSeq}
              telemetryCacheVersion={telemetryCacheVersion}
              onInspectDevice={(deviceId) => {
                setSelectedDeviceId(deviceId);
                setActiveView('operations');
              }}
              onDeleteDevice={handleDeleteDevice}
              onOpenVideohubSetup={handleOpenVideohubSetup}
              onOpenSimulatorBench={handleOpenSimulatorBench}
              onHydrateLiveState={loadTopologyLiveState}
              onQuickRoute={handleRouteForDevice}
              onQuickToggleLock={handleToggleLockForDevice}
              onQuickSetPortLabel={handleSetPortLabelForDevice}
              onQuickConfigurePortLabel={handleQuickConfigurePortLabel}
              onQuickSetTakeMode={handleSetTakeModeForDevice}
              onSetSignalState={handleSetSignalState}
            />
          </Suspense>
        </main>
      ) : (
        <main className="main-grid">
          <DeviceList
            devices={devices}
            selectedDeviceId={selectedDeviceId}
            onSelect={setSelectedDeviceId}
            onCreate={handleCreateDevice}
            onDelete={handleDeleteDevice}
            onOpenManage={() => setManageOpen(true)}
          />

          <div className="workspace-column">
            {(() => {
              const items: { id: string; title: string; node: ReactNode }[] = [
                {
                  id: 'telemetry',
                  title: 'Telemetría y Parámetros',
                  node: (
                    <ParametersPanel
                      device={selectedDevice}
                      parameters={selectedDevice ? parametersByDevice[selectedDevice.id] ?? [] : []}
                      polling={polling}
                      error={panelError}
                      onPollNow={() => void handlePollNow()}
                    />
                  ),
                },
                {
                  id: 'charts',
                  title: 'Gráficas de Telemetría',
                  node: (
                    <Suspense fallback={<div className="panel lazy-fallback">Loading telemetry charts…</div>}>
                      <DeviceDetailPanel
                        device={selectedDevice}
                        parameters={selectedDevice ? parametersByDevice[selectedDevice.id] ?? [] : []}
                        latestParameterEvent={latestParameterEvent}
                        alarmEventSeq={alarmEventSeq}
                      />
                    </Suspense>
                  ),
                },
              ];

              if (selectedDevice?.capabilities.includes('RouterControl')) {
                items.push({
                  id: 'router',
                  title: 'Router Matrix Control',
                  node: (
                    <RouterMatrixPanel
                      device={selectedDevice}
                      ports={portsByDevice[selectedDevice.id] ?? []}
                      crosspoints={crosspointsByDevice[selectedDevice.id] ?? []}
                      resolvedPortLabels={resolvedPortLabelsByDevice[selectedDevice.id]}
                      topologyId="default"
                      telemetryCacheVersion={telemetryCacheVersion}
                      error={panelError}
                      isAdmin={!authStatus?.authEnabled || authStatus.role === 'Admin'}
                      onRoute={handleRoute}
                      onToggleLock={handleToggleLock}
                      onForceUnlock={(dest, level) => handleToggleLock(dest, false, level, true)}
                    />
                  ),
                });
              }

              if (selectedDevice?.capabilities.includes('RouterConfigurationControl')) {
                items.push({
                  id: 'videohubSetup',
                  title: 'Videohub Setup',
                  node: (
                    <Suspense fallback={<div className="panel lazy-fallback">Loading Videohub Setup…</div>}>
                      <VideohubSetupPanel
                        device={selectedDevice}
                        config={routerConfigByDevice[selectedDevice.id] ?? null}
                        ports={portsByDevice[selectedDevice.id] ?? []}
                        authStatus={authStatus}
                        onSetPortLabel={handleSetPortLabel}
                        onSetTakeMode={handleSetTakeMode}
                        onSetSerialDirection={handleSetSerialDirection}
                        onSetOutputLock={handleToggleLock}
                        onRefreshConfig={handleRefreshRouterConfig}
                        onSnapshotRestored={() => loadDeviceDetails(selectedDevice)}
                      />
                    </Suspense>
                  ),
                });
              }

              items.push(
                {
                  id: 'salvos',
                  title: 'Salvos',
                  node: (
                    <SalvoPanel
                      devices={devices}
                      selectedDevice={selectedDevice}
                      selectedCrosspoints={selectedDevice ? crosspointsByDevice[selectedDevice.id] ?? [] : []}
                      salvos={salvos}
                      onSave={handleSaveSalvo}
                      onDelete={handleDeleteSalvo}
                      onExecute={handleExecuteSalvo}
                    />
                  ),
                },
                {
                  id: 'tielines',
                  title: 'Tie-Line Router',
                  node: (
                    <TieLineRouterPanel
                      devices={devices}
                      portsByDevice={portsByDevice}
                      authStatus={authStatus}
                      onExecuted={loadTopologyLiveState}
                    />
                  ),
                },
              );

              if (selectedDevice?.capabilities.includes('MediaRecorderControl')) {
                items.push({
                  id: 'recorder',
                  title: 'Media Recorder',
                  node: (
                    <Suspense fallback={<div className="panel lazy-fallback">Loading Media Recorder…</div>}>
                      <MediaRecorderPanel
                        device={selectedDevice}
                        state={recorderByDevice[selectedDevice.id] ?? null}
                        authStatus={authStatus}
                        onStateChange={(next) =>
                          setRecorderByDevice((prev) => ({ ...prev, [selectedDevice.id]: next }))
                        }
                      />
                    </Suspense>
                  ),
                });
              }

              if (selectedDevice?.capabilities.includes('TallyDisplay')) {
                items.push({
                  id: 'tally',
                  title: 'Tally Display',
                  node: (
                    <TallyDisplayPanel
                      device={selectedDevice}
                      displays={talliesByDevice[selectedDevice.id] ?? []}
                      error={panelError}
                      onSend={handleSendTally}
                    />
                  ),
                });
              }

              if (selectedDevice?.capabilities.includes('IntercomPanelControl')) {
                items.push({
                  id: 'intercom',
                  title: 'Intercom Panel',
                  node: (
                    <IntercomPanelView
                      device={selectedDevice}
                      state={intercomByDevice[selectedDevice.id] ?? null}
                      onStateChange={(next) =>
                        setIntercomByDevice((prev) => ({ ...prev, [selectedDevice.id]: next }))
                      }
                      canOperate={!authStatus?.authEnabled || authStatus.role !== 'Viewer'}
                    />
                  ),
                });
              }

              if (selectedDevice) {
                items.push({
                  id: 'customPanels',
                  title: 'Vistas Personalizadas',
                  node: (
                    <Suspense fallback={<div className="panel lazy-fallback">Cargando Vistas…</div>}>
                      <CustomPanelsView
                        authStatus={authStatus}
                        focusDeviceId={selectedDevice.id}
                        runtime={{
                          devices,
                          parametersByDevice,
                          alarms,
                          portsByDevice,
                          crosspointsByDevice,
                          salvos,
                          canOperate: !authStatus?.authEnabled || authStatus.role !== 'Viewer',
                        }}
                      />
                    </Suspense>
                  ),
                });
              }

              items.push({
                id: 'alarms',
                title: 'Consola de Alarmas',
                node: (
                  <AlarmConsole
                    alarms={alarms}
                    selectedDeviceId={selectedDeviceId}
                    onAcknowledge={handleAcknowledge}
                  />
                ),
              });

              const baseOrder = opsPanelOrder.length > 0 ? opsPanelOrder : DEFAULT_OPS_PANEL_ORDER;
              const ordered = [...items].sort((a, b) => {
                const ia = baseOrder.indexOf(a.id);
                const ib = baseOrder.indexOf(b.id);
                const ra = ia === -1 ? DEFAULT_OPS_PANEL_ORDER.indexOf(a.id) : ia;
                const rb = ib === -1 ? DEFAULT_OPS_PANEL_ORDER.indexOf(b.id) : ib;
                return (ra === -1 ? 999 : ra) - (rb === -1 ? 999 : rb);
              });

              const moveItem = (index: number, delta: number) => {
                const target = index + delta;
                if (target < 0 || target >= ordered.length) return;
                const nextIds = ordered.map((x) => x.id);
                const [moved] = nextIds.splice(index, 1);
                nextIds.splice(target, 0, moved);
                persistOpsOrder(nextIds);
              };

              const dropReorder = (draggedId: string, targetId: string) => {
                const nextIds = ordered.map((x) => x.id);
                const from = nextIds.indexOf(draggedId);
                const to = nextIds.indexOf(targetId);
                if (from === -1 || to === -1 || from === to) return;
                const [moved] = nextIds.splice(from, 1);
                nextIds.splice(to, 0, moved);
                persistOpsOrder(nextIds);
              };

              return ordered.map((item, idx) => (
                <CollapsibleOpsPanel
                  key={item.id}
                  panelId={item.id}
                  title={item.title}
                  collapsed={Boolean(opsCollapsed[item.id])}
                  canMoveUp={idx > 0}
                  canMoveDown={idx < ordered.length - 1}
                  onToggleCollapse={() => toggleOpsPanelCollapsed(item.id)}
                  onMoveUp={() => moveItem(idx, -1)}
                  onMoveDown={() => moveItem(idx, 1)}
                  onDropReorder={dropReorder}
                >
                  {item.node}
                </CollapsibleOpsPanel>
              ));
            })()}
          </div>
        </main>
      )}

      <DeviceConfigModal
        open={manageOpen}
        onClose={() => setManageOpen(false)}
        onOpenSimulatorBench={(deviceId) => {
          setManageOpen(false);
          handleOpenSimulatorBench(deviceId);
        }}
        onChanged={async () => {
          await loadSnapshot();
          await loadTopologyLiveState();
          setSignalEssenceSeq((n) => n + 1);
        }}
      />

      {workspacesOpen && (
        <Suspense fallback={null}>
          <WorkspaceConfigsModal
            open={workspacesOpen}
            authStatus={authStatus}
            onClose={() => setWorkspacesOpen(false)}
            onWorkspaceChanged={async () => {
              try {
                window.localStorage.removeItem('bm_last_topology_id');
              } catch {
                // Ignore storage errors.
              }
              setParametersByDevice({});
              setPortsByDevice({});
              setCrosspointsByDevice({});
              setRouterConfigByDevice({});
              setResolvedPortLabelsByDevice({});
              setTalliesByDevice({});
              setSignalEssencesByDevice({});
              setSelectedDeviceId(null);
              await loadSnapshot();
              await loadTopologyLiveState();
              setTopologyUpdateSeq((n) => n + 1);
              setSignalEssenceSeq((n) => n + 1);
            }}
          />
        </Suspense>
      )}

      {labOpen && (
        <Suspense fallback={null}>
          <StudioLabDrawer
            open={labOpen}
            devices={devices}
            authStatus={authStatus}
            onClose={() => setLabOpen(false)}
            onScenarioApplied={async () => {
              await loadSnapshot();
              await loadTopologyLiveState();
            }}
          />
        </Suspense>
      )}

      <LoginModal
        open={loginOpen}
        onAuthenticated={handleAuthenticated}
        onClose={authStatus?.authenticated ? () => setLoginOpen(false) : undefined}
      />
    </div>
  );
}
