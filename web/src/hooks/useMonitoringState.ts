import { useCallback, useEffect, useMemo, useState } from 'react';
import { ApiError, apiClient } from '../services/apiClient';
import type {
  Alarm,
  AuthStatus,
  AutomationExecutionRecord,
  AutomationRule,
  Crosspoint,
  DeviceSummary,
  IntercomPanelState,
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
} from '../types/broadcast';
import { useMonitoringHub } from './useMonitoringHub';

export type WorkspaceView =
  | 'operations'
  | 'topology'
  | 'studio'
  | 'panels'
  | 'simulators'
  | 'automation'
  | 'notifications'
  | 'audit'
  | 'mcr-wall';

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

interface UseMonitoringStateOptions {
  authToken: string | null;
  activeView: WorkspaceView;
  onAuthStatus: (status: AuthStatus) => void;
  onRequireLogin: () => void;
  onNavigateView: (view: WorkspaceView) => void;
  onSelectSimulatorDevice: (deviceId: string) => void;
}

export function useMonitoringState({
  authToken,
  activeView,
  onAuthStatus,
  onRequireLogin,
  onNavigateView,
  onSelectSimulatorDevice,
}: UseMonitoringStateOptions) {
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
  const [labAvailable, setLabAvailable] = useState(false);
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
  }, [loadAutomationData]);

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
        onAuthStatus(status);
        if (status.authEnabled && !status.authenticated) {
          onRequireLogin();
        } else {
          void loadSnapshot();
        }
      })
      .catch(() => {
        void loadSnapshot();
      });
    // eslint-disable-next-line react-hooks/exhaustive-deps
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

  const resetOnLogout = useCallback(() => {
    setDevices([]);
    setAlarms([]);
    setSalvos([]);
  }, []);

  const resetAfterWorkspaceChange = useCallback(async () => {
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
  }, [loadSnapshot, loadTopologyLiveState]);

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

  const handleOpenVideohubSetup = useCallback(
    (deviceId: string) => {
      setSelectedDeviceId(deviceId);
      onNavigateView('operations');
      window.setTimeout(() => {
        document.getElementById('videohub-setup-panel')?.scrollIntoView({
          behavior: 'smooth',
          block: 'start',
        });
      }, 80);
    },
    [onNavigateView],
  );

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

  const handleOpenSimulatorBench = useCallback(
    (deviceId: string) => {
      onSelectSimulatorDevice(deviceId);
      onNavigateView('simulators');
    },
    [onSelectSimulatorDevice, onNavigateView],
  );

  const activeAlarmsCount = alarms.filter((a) => a.state === 'Active').length;
  const criticalAlarmsCount = alarms.filter(
    (a) => a.state === 'Active' && a.severity === 'Critical',
  ).length;

  return {
    hub,
    devices,
    selectedDeviceId,
    setSelectedDeviceId,
    selectedDevice,
    parametersByDevice,
    portsByDevice,
    crosspointsByDevice,
    routerConfigByDevice,
    resolvedPortLabelsByDevice,
    talliesByDevice,
    switcherByDevice,
    recorderByDevice,
    setRecorderByDevice,
    intercomByDevice,
    setIntercomByDevice,
    signalEssencesByDevice,
    signalEssenceSeq,
    setSignalEssenceSeq,
    telemetryCacheVersion,
    salvos,
    automationRules,
    automationExecutions,
    alarms,
    loading,
    polling,
    globalError,
    panelError,
    labAvailable,
    latestParameterEvent,
    alarmEventSeq,
    topologyUpdateSeq,
    activeAlarmsCount,
    criticalAlarmsCount,
    loadAutomationData,
    loadSnapshot,
    loadDeviceDetails,
    loadTopologyLiveState,
    hydrateStudioState,
    resetOnLogout,
    resetAfterWorkspaceChange,
    handleCreateDevice,
    handleDeleteDevice,
    handlePollNow,
    handleRouteForDevice,
    handleRoute,
    handleToggleLockForDevice,
    handleToggleLock,
    handleSetPortLabelForDevice,
    handleQuickConfigurePortLabel,
    handleSetTakeModeForDevice,
    handleSetPortLabel,
    handleSetTakeMode,
    handleSetSerialDirection,
    handleRefreshRouterConfig,
    handleOpenVideohubSetup,
    handleOpenSimulatorBench,
    handleSaveSalvo,
    handleDeleteSalvo,
    handleExecuteSalvo,
    handleSendTallyForDevice,
    handleSendTally,
    handleSwitcherPreview,
    handleSwitcherProgram,
    handleSwitcherCut,
    handleSetSignalState,
    handleCreateDemoSwitcher,
    handleAcknowledge,
    handleSaveAutomationRule,
    handleDeleteAutomationRule,
    handleTestAutomationRule,
  };
}
