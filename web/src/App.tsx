import { Suspense, lazy, useEffect, useMemo, useState } from 'react';
import { DeviceConfigModal } from './components/config/DeviceConfigModal';
import { LoginModal } from './components/common/LoginModal';
import { OperationsWorkspaceView } from './components/operations/OperationsWorkspaceView';
import { StatusBar } from './components/common/StatusBar';
import { useMonitoringState, type WorkspaceView } from './hooks/useMonitoringState';
import { getAuthToken, setAuthToken } from './services/apiClient';
import type { AuthStatus, LoginResponse } from './types/broadcast';

const AuditLogPanel = lazy(() =>
  import('./components/studio/AuditLogPanel').then((m) => ({ default: m.AuditLogPanel })),
);
const AutomationRulesPanel = lazy(() =>
  import('./components/studio/AutomationRulesPanel').then((m) => ({ default: m.AutomationRulesPanel })),
);
const CustomPanelsView = lazy(() =>
  import('./components/panels/CustomPanelsView').then((m) => ({ default: m.CustomPanelsView })),
);
const McrWallView = lazy(() =>
  import('./components/studio/McrWallView').then((m) => ({ default: m.McrWallView })),
);
const NotificationsPanel = lazy(() =>
  import('./components/studio/NotificationsPanel').then((m) => ({ default: m.NotificationsPanel })),
);
const SimulatorBenchView = lazy(() =>
  import('./components/simulators/SimulatorBenchView').then((m) => ({ default: m.SimulatorBenchView })),
);
const StudioLabDrawer = lazy(() =>
  import('./components/studio/StudioLabDrawer').then((m) => ({ default: m.StudioLabDrawer })),
);
const TopologyView = lazy(() =>
  import('./components/topology/TopologyView').then((m) => ({ default: m.TopologyView })),
);
const VirtualStudioView = lazy(() =>
  import('./components/studio/VirtualStudioView').then((m) => ({ default: m.VirtualStudioView })),
);
const WorkspaceConfigsModal = lazy(() =>
  import('./components/config/WorkspaceConfigsModal').then((m) => ({ default: m.WorkspaceConfigsModal })),
);

export function App() {
  const [manageOpen, setManageOpen] = useState(false);
  const [workspacesOpen, setWorkspacesOpen] = useState(false);
  const [labOpen, setLabOpen] = useState(false);
  const [loginOpen, setLoginOpen] = useState(false);
  const [authStatus, setAuthStatus] = useState<AuthStatus | null>(null);
  const [authToken, setAuthTokenState] = useState<string | null>(() => getAuthToken());
  const urlParams = useMemo(() => new URLSearchParams(window.location.search), []);
  const isSimulatorsPopOut = urlParams.get('view') === 'simulators';
  const [simulatorBenchDeviceId, setSimulatorBenchDeviceId] = useState<string | null>(
    () => urlParams.get('device'),
  );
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

  const m = useMonitoringState({
    authToken,
    activeView,
    onAuthStatus: setAuthStatus,
    onRequireLogin: () => setLoginOpen(true),
    onNavigateView: setActiveView,
    onSelectSimulatorDevice: setSimulatorBenchDeviceId,
  });

  const handleAuthenticated = (login: LoginResponse) => {
    setAuthTokenState(login.token);
    setAuthStatus({
      authEnabled: true,
      authenticated: true,
      username: login.username,
      role: login.role,
    });
    setLoginOpen(false);
    void m.loadSnapshot();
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
    m.resetOnLogout();
    setLoginOpen(true);
  };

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
            devices={m.devices}
            alarms={m.alarms}
            portsByDevice={m.portsByDevice}
            crosspointsByDevice={m.crosspointsByDevice}
            talliesByDevice={m.talliesByDevice}
            parametersByDevice={m.parametersByDevice}
            routerConfigsByDevice={m.routerConfigByDevice}
            switcherByDevice={m.switcherByDevice}
            signalEssencesByDevice={m.signalEssencesByDevice}
            resolvedPortLabelsByDevice={m.resolvedPortLabelsByDevice}
            topologyUpdateSeq={m.topologyUpdateSeq}
            signalEssenceSeq={m.signalEssenceSeq}
            alarmEventSeq={m.alarmEventSeq}
            onHydrateLiveState={m.hydrateStudioState}
            onExit={() => setActiveView('operations')}
          />
        </Suspense>
      )}

      <StatusBar
        hubStatus={m.hub.status}
        lastEventAt={m.hub.lastEventAt}
        lastError={m.hub.lastError}
        activeAlarmsCount={m.activeAlarmsCount}
        criticalAlarmsCount={m.criticalAlarmsCount}
        loading={m.loading}
        authStatus={authStatus}
        labAvailable={m.labAvailable}
        onOpenLab={() => setLabOpen(true)}
        onOpenWorkspaces={() => setWorkspacesOpen(true)}
        onOpenMcrWall={() => setActiveView('mcr-wall')}
        onRefresh={() => void m.loadSnapshot()}
        onOpenLogin={() => setLoginOpen(true)}
        onLogout={handleLogout}
      />

      {m.globalError && <div className="banner-error">{m.globalError}</div>}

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
                devices: m.devices,
                parametersByDevice: m.parametersByDevice,
                alarms: m.alarms,
                portsByDevice: m.portsByDevice,
                crosspointsByDevice: m.crosspointsByDevice,
                salvos: m.salvos,
                canOperate: !authStatus?.authEnabled || authStatus.role !== 'Viewer',
                onNavigate: (target) => {
                  if (target.deviceId) m.setSelectedDeviceId(target.deviceId);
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
              devices={m.devices}
              salvos={m.salvos}
              rules={m.automationRules}
              executions={m.automationExecutions}
              authStatus={authStatus}
              onSaveRule={m.handleSaveAutomationRule}
              onDeleteRule={m.handleDeleteAutomationRule}
              onTestRule={m.handleTestAutomationRule}
              onRefresh={m.loadAutomationData}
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
              devices={m.devices}
              portsByDevice={m.portsByDevice}
              crosspointsByDevice={m.crosspointsByDevice}
              talliesByDevice={m.talliesByDevice}
              switcherByDevice={m.switcherByDevice}
              intercomByDevice={m.intercomByDevice}
              signalEssencesByDevice={m.signalEssencesByDevice}
              resolvedPortLabelsByDevice={m.resolvedPortLabelsByDevice}
              salvos={m.salvos}
              authStatus={authStatus}
              onHydrate={m.hydrateStudioState}
              onRoute={m.handleRouteForDevice}
              onToggleLock={m.handleToggleLockForDevice}
              onExecuteSalvo={m.handleExecuteSalvo}
              onSendTally={m.handleSendTallyForDevice}
              onSelectPreview={m.handleSwitcherPreview}
              onSelectProgram={m.handleSwitcherProgram}
              onCut={m.handleSwitcherCut}
              onCreateDemoSwitcher={m.handleCreateDemoSwitcher}
              onIntercomStateChange={(deviceId, next) =>
                m.setIntercomByDevice((prev) => ({ ...prev, [deviceId]: next }))
              }
            />
          </Suspense>
        </main>
      ) : activeView === 'topology' ? (
        <main className="topology-main">
          <Suspense fallback={<div className="panel lazy-fallback">Loading Signal Flow…</div>}>
            <TopologyView
              devices={m.devices}
              alarms={m.alarms}
              portsByDevice={m.portsByDevice}
              crosspointsByDevice={m.crosspointsByDevice}
              talliesByDevice={m.talliesByDevice}
              parametersByDevice={m.parametersByDevice}
              routerConfigsByDevice={m.routerConfigByDevice}
              resolvedPortLabelsByDevice={m.resolvedPortLabelsByDevice}
              signalEssencesByDevice={m.signalEssencesByDevice}
              authStatus={authStatus}
              topologyUpdateSeq={m.topologyUpdateSeq}
              signalEssenceSeq={m.signalEssenceSeq}
              telemetryCacheVersion={m.telemetryCacheVersion}
              onInspectDevice={(deviceId) => {
                m.setSelectedDeviceId(deviceId);
                setActiveView('operations');
              }}
              onDeleteDevice={m.handleDeleteDevice}
              onOpenVideohubSetup={m.handleOpenVideohubSetup}
              onOpenSimulatorBench={m.handleOpenSimulatorBench}
              onHydrateLiveState={m.loadTopologyLiveState}
              onQuickRoute={m.handleRouteForDevice}
              onQuickToggleLock={m.handleToggleLockForDevice}
              onQuickSetPortLabel={m.handleSetPortLabelForDevice}
              onQuickConfigurePortLabel={m.handleQuickConfigurePortLabel}
              onQuickSetTakeMode={m.handleSetTakeModeForDevice}
              onSetSignalState={m.handleSetSignalState}
            />
          </Suspense>
        </main>
      ) : (
        <OperationsWorkspaceView
          devices={m.devices}
          selectedDeviceId={m.selectedDeviceId}
          selectedDevice={m.selectedDevice}
          parametersByDevice={m.parametersByDevice}
          portsByDevice={m.portsByDevice}
          crosspointsByDevice={m.crosspointsByDevice}
          routerConfigByDevice={m.routerConfigByDevice}
          resolvedPortLabelsByDevice={m.resolvedPortLabelsByDevice}
          talliesByDevice={m.talliesByDevice}
          recorderByDevice={m.recorderByDevice}
          intercomByDevice={m.intercomByDevice}
          salvos={m.salvos}
          alarms={m.alarms}
          authStatus={authStatus}
          polling={m.polling}
          panelError={m.panelError}
          latestParameterEvent={m.latestParameterEvent}
          alarmEventSeq={m.alarmEventSeq}
          telemetryCacheVersion={m.telemetryCacheVersion}
          onSelectDevice={m.setSelectedDeviceId}
          onCreateDevice={m.handleCreateDevice}
          onDeleteDevice={m.handleDeleteDevice}
          onOpenManage={() => setManageOpen(true)}
          onPollNow={m.handlePollNow}
          onRoute={m.handleRoute}
          onToggleLock={m.handleToggleLock}
          onSetPortLabel={m.handleSetPortLabel}
          onSetTakeMode={m.handleSetTakeMode}
          onSetSerialDirection={m.handleSetSerialDirection}
          onRefreshRouterConfig={m.handleRefreshRouterConfig}
          onLoadDeviceDetails={m.loadDeviceDetails}
          onSaveSalvo={m.handleSaveSalvo}
          onDeleteSalvo={m.handleDeleteSalvo}
          onExecuteSalvo={m.handleExecuteSalvo}
          onLoadTopologyLiveState={m.loadTopologyLiveState}
          onRecorderStateChange={(deviceId, next) =>
            m.setRecorderByDevice((prev) => ({ ...prev, [deviceId]: next }))
          }
          onIntercomStateChange={(deviceId, next) =>
            m.setIntercomByDevice((prev) => ({ ...prev, [deviceId]: next }))
          }
          onSendTally={m.handleSendTally}
          onAcknowledge={m.handleAcknowledge}
        />
      )}

      <DeviceConfigModal
        open={manageOpen}
        onClose={() => setManageOpen(false)}
        onOpenSimulatorBench={(deviceId) => {
          setManageOpen(false);
          m.handleOpenSimulatorBench(deviceId);
        }}
        onChanged={async () => {
          await m.loadSnapshot();
          await m.loadTopologyLiveState();
          m.setSignalEssenceSeq((n) => n + 1);
        }}
      />

      {workspacesOpen && (
        <Suspense fallback={null}>
          <WorkspaceConfigsModal
            open={workspacesOpen}
            authStatus={authStatus}
            onClose={() => setWorkspacesOpen(false)}
            onWorkspaceChanged={m.resetAfterWorkspaceChange}
          />
        </Suspense>
      )}

      {labOpen && (
        <Suspense fallback={null}>
          <StudioLabDrawer
            open={labOpen}
            devices={m.devices}
            authStatus={authStatus}
            onClose={() => setLabOpen(false)}
            onScenarioApplied={async () => {
              await m.loadSnapshot();
              await m.loadTopologyLiveState();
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
