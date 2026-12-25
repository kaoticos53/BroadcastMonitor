import { Suspense, lazy, useCallback, useMemo, useState, type ReactNode } from 'react';
import type {
  Alarm,
  AuthStatus,
  Crosspoint,
  DeviceSummary,
  IntercomPanelState,
  MediaRecorderState,
  Parameter,
  ParameterChangedEvent,
  ResolvedPortLabel,
  RouterConfigurationSnapshot,
  RouterPort,
  RoutingSalvo,
  SalvoExecutionResult,
  SendUmdRequest,
  SetPortLabelRequest,
  SetSerialDirectionRequest,
  SetTakeModeRequest,
  UpsertDeviceRequest,
  UpsertSalvoRequest,
} from '../../types/broadcast';
import { AlarmConsole } from './AlarmConsole';
import { CollapsibleOpsPanel } from './CollapsibleOpsPanel';
import { DeviceList } from './DeviceList';
import { IntercomPanelView } from '../devices/IntercomPanelView';
import { ParametersPanel } from './ParametersPanel';
import { RouterMatrixPanel } from '../routing/RouterMatrixPanel';
import { SalvoPanel } from '../routing/SalvoPanel';
import { TallyDisplayPanel } from '../devices/TallyDisplayPanel';
import { TieLineRouterPanel } from '../routing/TieLineRouterPanel';

const CustomPanelsView = lazy(() =>
  import('../panels/CustomPanelsView').then((m) => ({ default: m.CustomPanelsView })),
);
const DeviceDetailPanel = lazy(() =>
  import('./DeviceDetailPanel').then((m) => ({ default: m.DeviceDetailPanel })),
);
const MediaRecorderPanel = lazy(() =>
  import('../devices/MediaRecorderPanel').then((m) => ({ default: m.MediaRecorderPanel })),
);
const VideohubSetupPanel = lazy(() =>
  import('../routing/VideohubSetupPanel').then((m) => ({ default: m.VideohubSetupPanel })),
);

const DEFAULT_OPS_PANEL_ORDER = [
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
];

interface OperationsWorkspaceViewProps {
  devices: DeviceSummary[];
  selectedDeviceId: string | null;
  selectedDevice: DeviceSummary | null;
  parametersByDevice: Record<string, Parameter[]>;
  portsByDevice: Record<string, RouterPort[]>;
  crosspointsByDevice: Record<string, Crosspoint[]>;
  routerConfigByDevice: Record<string, RouterConfigurationSnapshot>;
  resolvedPortLabelsByDevice: Record<string, ResolvedPortLabel[]>;
  talliesByDevice: Record<string, import('../../types/broadcast').UmdUpdate[]>;
  recorderByDevice: Record<string, MediaRecorderState>;
  intercomByDevice: Record<string, IntercomPanelState>;
  salvos: RoutingSalvo[];
  alarms: Alarm[];
  authStatus: AuthStatus | null;
  polling: boolean;
  panelError: string | null;
  latestParameterEvent: ParameterChangedEvent | null;
  alarmEventSeq: number;
  telemetryCacheVersion: number;
  onSelectDevice: (id: string) => void;
  onCreateDevice: (request: UpsertDeviceRequest) => Promise<void>;
  onDeleteDevice: (deviceId: string) => Promise<void>;
  onOpenManage: () => void;
  onPollNow: () => Promise<void>;
  onRoute: (destinationIndex: number, sourceIndex: number, level: string) => Promise<void>;
  onToggleLock: (destinationIndex: number, isLocked: boolean, level: string, forceUnlock?: boolean) => Promise<void>;
  onSetPortLabel: (payload: SetPortLabelRequest) => Promise<void>;
  onSetTakeMode: (payload: SetTakeModeRequest) => Promise<void>;
  onSetSerialDirection: (payload: SetSerialDirectionRequest) => Promise<void>;
  onRefreshRouterConfig: () => Promise<void>;
  onLoadDeviceDetails: (device: DeviceSummary) => Promise<void>;
  onSaveSalvo: (id: string | null, payload: UpsertSalvoRequest) => Promise<void>;
  onDeleteSalvo: (salvoId: string) => Promise<void>;
  onExecuteSalvo: (salvoId: string) => Promise<SalvoExecutionResult>;
  onLoadTopologyLiveState: (topologyId?: string) => Promise<void>;
  onRecorderStateChange: (deviceId: string, next: MediaRecorderState) => void;
  onIntercomStateChange: (deviceId: string, next: IntercomPanelState) => void;
  onSendTally: (payload: SendUmdRequest) => Promise<void>;
  onAcknowledge: (alarmId: string) => Promise<void>;
}

export function OperationsWorkspaceView(props: OperationsWorkspaceViewProps) {
  const {
    devices,
    selectedDeviceId,
    selectedDevice,
    parametersByDevice,
    portsByDevice,
    crosspointsByDevice,
    routerConfigByDevice,
    resolvedPortLabelsByDevice,
    talliesByDevice,
    recorderByDevice,
    intercomByDevice,
    salvos,
    alarms,
    authStatus,
    polling,
    panelError,
    latestParameterEvent,
    alarmEventSeq,
    telemetryCacheVersion,
    onSelectDevice,
    onCreateDevice,
    onDeleteDevice,
    onOpenManage,
    onPollNow,
    onRoute,
    onToggleLock,
    onSetPortLabel,
    onSetTakeMode,
    onSetSerialDirection,
    onRefreshRouterConfig,
    onLoadDeviceDetails,
    onSaveSalvo,
    onDeleteSalvo,
    onExecuteSalvo,
    onLoadTopologyLiveState,
    onRecorderStateChange,
    onIntercomStateChange,
    onSendTally,
    onAcknowledge,
  } = props;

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

  const orderedItems = useMemo(() => {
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
            onPollNow={() => void onPollNow()}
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
            onRoute={onRoute}
            onToggleLock={onToggleLock}
            onForceUnlock={(dest, level) => onToggleLock(dest, false, level, true)}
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
              onSetPortLabel={onSetPortLabel}
              onSetTakeMode={onSetTakeMode}
              onSetSerialDirection={onSetSerialDirection}
              onSetOutputLock={onToggleLock}
              onRefreshConfig={onRefreshRouterConfig}
              onSnapshotRestored={() => onLoadDeviceDetails(selectedDevice)}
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
            onSave={onSaveSalvo}
            onDelete={onDeleteSalvo}
            onExecute={onExecuteSalvo}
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
            onExecuted={onLoadTopologyLiveState}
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
              onStateChange={(next) => onRecorderStateChange(selectedDevice.id, next)}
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
            onSend={onSendTally}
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
            onStateChange={(next) => onIntercomStateChange(selectedDevice.id, next)}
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
          onAcknowledge={onAcknowledge}
        />
      ),
    });

    const baseOrder = opsPanelOrder.length > 0 ? opsPanelOrder : DEFAULT_OPS_PANEL_ORDER;
    return [...items].sort((a, b) => {
      const ia = baseOrder.indexOf(a.id);
      const ib = baseOrder.indexOf(b.id);
      const ra = ia === -1 ? DEFAULT_OPS_PANEL_ORDER.indexOf(a.id) : ia;
      const rb = ib === -1 ? DEFAULT_OPS_PANEL_ORDER.indexOf(b.id) : ib;
      return (ra === -1 ? 999 : ra) - (rb === -1 ? 999 : rb);
    });
  }, [
    devices,
    selectedDeviceId,
    selectedDevice,
    parametersByDevice,
    portsByDevice,
    crosspointsByDevice,
    routerConfigByDevice,
    resolvedPortLabelsByDevice,
    talliesByDevice,
    recorderByDevice,
    intercomByDevice,
    salvos,
    alarms,
    authStatus,
    polling,
    panelError,
    latestParameterEvent,
    alarmEventSeq,
    telemetryCacheVersion,
    opsPanelOrder,
    onPollNow,
    onRoute,
    onToggleLock,
    onSetPortLabel,
    onSetTakeMode,
    onSetSerialDirection,
    onRefreshRouterConfig,
    onLoadDeviceDetails,
    onSaveSalvo,
    onDeleteSalvo,
    onExecuteSalvo,
    onLoadTopologyLiveState,
    onRecorderStateChange,
    onIntercomStateChange,
    onSendTally,
    onAcknowledge,
  ]);

  const moveItem = (index: number, delta: number) => {
    const target = index + delta;
    if (target < 0 || target >= orderedItems.length) return;
    const nextIds = orderedItems.map((x) => x.id);
    const [moved] = nextIds.splice(index, 1);
    nextIds.splice(target, 0, moved);
    persistOpsOrder(nextIds);
  };

  const dropReorder = (draggedId: string, targetId: string) => {
    const nextIds = orderedItems.map((x) => x.id);
    const from = nextIds.indexOf(draggedId);
    const to = nextIds.indexOf(targetId);
    if (from === -1 || to === -1 || from === to) return;
    const [moved] = nextIds.splice(from, 1);
    nextIds.splice(to, 0, moved);
    persistOpsOrder(nextIds);
  };

  return (
    <main className="main-grid">
      <DeviceList
        devices={devices}
        selectedDeviceId={selectedDeviceId}
        onSelect={onSelectDevice}
        onCreate={onCreateDevice}
        onDelete={onDeleteDevice}
        onOpenManage={onOpenManage}
      />

      <div className="workspace-column">
        {orderedItems.map((item, idx) => (
          <CollapsibleOpsPanel
            key={item.id}
            panelId={item.id}
            title={item.title}
            collapsed={Boolean(opsCollapsed[item.id])}
            canMoveUp={idx > 0}
            canMoveDown={idx < orderedItems.length - 1}
            onToggleCollapse={() => toggleOpsPanelCollapsed(item.id)}
            onMoveUp={() => moveItem(idx, -1)}
            onMoveDown={() => moveItem(idx, 1)}
            onDropReorder={dropReorder}
          >
            {item.node}
          </CollapsibleOpsPanel>
        ))}
      </div>
    </main>
  );
}
