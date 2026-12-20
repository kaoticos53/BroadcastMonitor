import { useCallback, useEffect, useMemo, useState } from 'react';
import { AlarmConsole } from './components/AlarmConsole';
import { AuditLogPanel } from './components/AuditLogPanel';
import { DeviceConfigModal } from './components/DeviceConfigModal';
import { DeviceDetailPanel } from './components/DeviceDetailPanel';
import { DeviceList } from './components/DeviceList';
import { LoginModal } from './components/LoginModal';
import { ParametersPanel } from './components/ParametersPanel';
import { RouterMatrixPanel } from './components/RouterMatrixPanel';
import { SalvoPanel } from './components/SalvoPanel';
import { StatusBar } from './components/StatusBar';
import { TallyDisplayPanel } from './components/TallyDisplayPanel';
import { TopologyView } from './components/TopologyView';
import { useMonitoringHub } from './hooks/useMonitoringHub';
import { apiClient, getAuthToken, setAuthToken } from './services/apiClient';
import type {
  Alarm,
  AuthStatus,
  Crosspoint,
  DeviceSummary,
  LoginResponse,
  Parameter,
  ParameterChangedEvent,
  RouterPort,
  RoutingSalvo,
  SendUmdRequest,
  UmdUpdate,
  UpsertDeviceRequest,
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
  const [talliesByDevice, setTalliesByDevice] = useState<Record<string, UmdUpdate[]>>({});
  const [salvos, setSalvos] = useState<RoutingSalvo[]>([]);
  const [alarms, setAlarms] = useState<Alarm[]>([]);
  const [loading, setLoading] = useState(false);
  const [polling, setPolling] = useState(false);
  const [globalError, setGlobalError] = useState<string | null>(null);
  const [panelError, setPanelError] = useState<string | null>(null);
  const [manageOpen, setManageOpen] = useState(false);
  const [loginOpen, setLoginOpen] = useState(false);
  const [authStatus, setAuthStatus] = useState<AuthStatus | null>(null);
  const [authToken, setAuthTokenState] = useState<string | null>(() => getAuthToken());
  const [activeView, setActiveView] = useState<'operations' | 'topology' | 'audit'>('operations');
  const [latestParameterEvent, setLatestParameterEvent] = useState<ParameterChangedEvent | null>(null);
  const [alarmEventSeq, setAlarmEventSeq] = useState(0);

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
      setSelectedDeviceId((prev) => {
        if (prev && fetchedDevices.some((d) => d.id === prev)) {
          return prev;
        }
        return fetchedDevices[0]?.id ?? null;
      });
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

      if (device.capabilities.includes('TallyDisplay')) {
        const displays = await apiClient.getTallies(device.id);
        setTalliesByDevice((prev) => ({ ...prev, [device.id]: displays }));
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
    },
    onAlarmRaised: (event) => {
      setAlarms((prev) => upsertAlarmList(prev, event.alarm));
      setAlarmEventSeq((n) => n + 1);
    },
    onAlarmCleared: (event) => {
      setAlarms((prev) => upsertAlarmList(prev, event.alarm));
      setAlarmEventSeq((n) => n + 1);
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
    },
    onRouterInventoryChanged: (event) => {
      setPortsByDevice((prev) => ({ ...prev, [event.deviceId]: event.ports }));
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
    },
    onReconnected: () => {
      void loadSnapshot();
      if (selectedDevice) {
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

  const handleDeleteDevice = async (deviceId: string) => {
    await apiClient.deleteDevice(deviceId);
    setDevices((prev) => {
      const remaining = prev.filter((d) => d.id !== deviceId);
      setSelectedDeviceId((curr) => (curr === deviceId ? remaining[0]?.id ?? null : curr));
      return remaining;
    });
  };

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

  const handleRoute = async (
    destinationIndex: number,
    sourceIndex: number,
    level: string,
  ) => {
    if (!selectedDevice) return;
    const updated = await apiClient.routeCrosspoint(
      selectedDevice.id,
      destinationIndex,
      sourceIndex,
      level,
    );
    setCrosspointsByDevice((prev) => {
      const current = prev[selectedDevice.id] ?? [];
      const next = current.filter(
        (c) =>
          !(
            c.level.toLowerCase() === updated.level.toLowerCase() &&
            c.destinationIndex === updated.destinationIndex
          ),
      );
      next.push(updated);
      next.sort((a, b) => a.destinationIndex - b.destinationIndex);
      return { ...prev, [selectedDevice.id]: next };
    });
  };

  const handleToggleLock = async (
    destinationIndex: number,
    isLocked: boolean,
    level: string,
  ) => {
    if (!selectedDevice) return;
    const updated = await apiClient.setOutputLock(
      selectedDevice.id,
      destinationIndex,
      isLocked,
      level,
    );
    setCrosspointsByDevice((prev) => {
      const current = prev[selectedDevice.id] ?? [];
      const next = current.filter(
        (c) =>
          !(
            c.level.toLowerCase() === updated.level.toLowerCase() &&
            c.destinationIndex === updated.destinationIndex
          ),
      );
      next.push(updated);
      next.sort((a, b) => a.destinationIndex - b.destinationIndex);
      return { ...prev, [selectedDevice.id]: next };
    });
    setPortsByDevice((prev) => ({
      ...prev,
      [selectedDevice.id]: (prev[selectedDevice.id] ?? []).map((p) =>
        p.direction === 'Output' &&
        p.index === destinationIndex &&
        (!p.level || p.level.toLowerCase() === level.toLowerCase())
          ? { ...p, isLocked: updated.isLocked }
          : p,
      ),
    }));
  };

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

  const handleSendTally = async (payload: SendUmdRequest) => {
    if (!selectedDevice) return;
    const sent = await apiClient.sendTally(selectedDevice.id, payload);
    setTalliesByDevice((prev) => ({
      ...prev,
      [selectedDevice.id]: upsertUmdList(prev[selectedDevice.id] ?? [], sent),
    }));
  };

  const handleAcknowledge = async (alarmId: string) => {
    const acked = await apiClient.acknowledgeAlarm(alarmId, 'operator');
    setAlarms((prev) => upsertAlarmList(prev, acked));
  };

  const activeAlarmsCount = alarms.filter((a) => a.state === 'Active').length;
  const criticalAlarmsCount = alarms.filter(
    (a) => a.state === 'Active' && a.severity === 'Critical',
  ).length;

  return (
    <div className="app-shell">
      <StatusBar
        hubStatus={hub.status}
        lastEventAt={hub.lastEventAt}
        lastError={hub.lastError}
        activeAlarmsCount={activeAlarmsCount}
        criticalAlarmsCount={criticalAlarmsCount}
        loading={loading}
        authStatus={authStatus}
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
          className={`btn btn-sm ${activeView === 'audit' ? 'btn-primary' : 'btn-secondary'}`}
          onClick={() => setActiveView('audit')}
        >
          Audit Log
        </button>
      </nav>

      {activeView === 'audit' ? (
        <main className="topology-main">
          <AuditLogPanel />
        </main>
      ) : activeView === 'topology' ? (
        <main className="topology-main">
          <TopologyView
            devices={devices}
            alarms={alarms}
            onInspectDevice={(deviceId) => {
              setSelectedDeviceId(deviceId);
              setActiveView('operations');
            }}
          />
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
            <ParametersPanel
              device={selectedDevice}
              parameters={selectedDevice ? parametersByDevice[selectedDevice.id] ?? [] : []}
              polling={polling}
              error={panelError}
              onPollNow={() => void handlePollNow()}
            />

            <DeviceDetailPanel
              device={selectedDevice}
              parameters={selectedDevice ? parametersByDevice[selectedDevice.id] ?? [] : []}
              latestParameterEvent={latestParameterEvent}
              alarmEventSeq={alarmEventSeq}
            />

            {selectedDevice?.capabilities.includes('RouterControl') && (
              <RouterMatrixPanel
                device={selectedDevice}
                ports={portsByDevice[selectedDevice.id] ?? []}
                crosspoints={crosspointsByDevice[selectedDevice.id] ?? []}
                error={panelError}
                onRoute={handleRoute}
                onToggleLock={handleToggleLock}
              />
            )}

            <SalvoPanel
              devices={devices}
              selectedDevice={selectedDevice}
              selectedCrosspoints={selectedDevice ? crosspointsByDevice[selectedDevice.id] ?? [] : []}
              salvos={salvos}
              onSave={handleSaveSalvo}
              onDelete={handleDeleteSalvo}
              onExecute={handleExecuteSalvo}
            />

            {selectedDevice?.capabilities.includes('TallyDisplay') && (
              <TallyDisplayPanel
                device={selectedDevice}
                displays={talliesByDevice[selectedDevice.id] ?? []}
                error={panelError}
                onSend={handleSendTally}
              />
            )}

            <AlarmConsole
              alarms={alarms}
              selectedDeviceId={selectedDeviceId}
              onAcknowledge={handleAcknowledge}
            />
          </div>
        </main>
      )}

      <DeviceConfigModal
        open={manageOpen}
        onClose={() => setManageOpen(false)}
        onChanged={loadSnapshot}
      />

      <LoginModal
        open={loginOpen}
        onAuthenticated={handleAuthenticated}
        onClose={authStatus?.authenticated ? () => setLoginOpen(false) : undefined}
      />
    </div>
  );
}
