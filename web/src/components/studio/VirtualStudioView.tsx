import { useEffect } from 'react';
import type {
  AuthStatus,
  Crosspoint,
  DeviceSummary,
  IntercomPanelState,
  ResolvedPortLabel,
  RouterPort,
  RoutingSalvo,
  SalvoExecutionResult,
  SendUmdRequest,
  SignalEssence,
  SwitcherState,
  UmdUpdate,
} from '../../types/broadcast';
import { IntercomPanelView } from '../devices/IntercomPanelView';
import { MultiviewerWallPanel } from '../devices/MultiviewerWallPanel';
import { VirtualButtonPanel } from './VirtualButtonPanel';
import { VirtualSwitcherPanel } from './VirtualSwitcherPanel';

interface VirtualStudioViewProps {
  devices: DeviceSummary[];
  portsByDevice: Record<string, RouterPort[]>;
  crosspointsByDevice: Record<string, Crosspoint[]>;
  talliesByDevice: Record<string, UmdUpdate[]>;
  switcherByDevice: Record<string, SwitcherState>;
  intercomByDevice?: Record<string, IntercomPanelState>;
  signalEssencesByDevice?: Record<string, SignalEssence[]>;
  resolvedPortLabelsByDevice?: Record<string, ResolvedPortLabel[]>;
  salvos: RoutingSalvo[];
  authStatus: AuthStatus | null;
  onHydrate: () => Promise<void>;
  onRoute: (
    deviceId: string,
    destinationIndex: number,
    sourceIndex: number,
    level: string,
  ) => Promise<void>;
  onToggleLock: (
    deviceId: string,
    destinationIndex: number,
    isLocked: boolean,
    level: string,
  ) => Promise<void>;
  onExecuteSalvo: (salvoId: string) => Promise<SalvoExecutionResult>;
  onSendTally: (deviceId: string, payload: SendUmdRequest) => Promise<void>;
  onSelectPreview: (deviceId: string, sourceIndex: number) => Promise<void>;
  onSelectProgram: (deviceId: string, sourceIndex: number) => Promise<void>;
  onCut: (deviceId: string) => Promise<void>;
  onCreateDemoSwitcher: () => Promise<void>;
  onIntercomStateChange?: (deviceId: string, next: IntercomPanelState) => void;
}

export function VirtualStudioView({
  devices,
  portsByDevice,
  crosspointsByDevice,
  talliesByDevice,
  switcherByDevice,
  intercomByDevice,
  signalEssencesByDevice,
  resolvedPortLabelsByDevice,
  salvos,
  authStatus,
  onHydrate,
  onRoute,
  onToggleLock,
  onExecuteSalvo,
  onSendTally,
  onSelectPreview,
  onSelectProgram,
  onCut,
  onCreateDemoSwitcher,
  onIntercomStateChange,
}: VirtualStudioViewProps) {
  const canOperate =
    !authStatus?.authEnabled || authStatus.role === 'Operator' || authStatus.role === 'Admin';
  const canAdmin = !authStatus?.authEnabled || authStatus.role === 'Admin';

  useEffect(() => {
    void onHydrate();
  }, [onHydrate]);

  return (
    <div className="studio-grid">
      <MultiviewerWallPanel
        devices={devices}
        talliesByDevice={talliesByDevice}
        portsByDevice={portsByDevice}
        crosspointsByDevice={crosspointsByDevice}
        switcherByDevice={switcherByDevice}
        signalEssencesByDevice={signalEssencesByDevice}
        resolvedPortLabelsByDevice={resolvedPortLabelsByDevice}
        canOperate={canOperate}
        onSendTally={onSendTally}
      />

      <VirtualSwitcherPanel
        devices={devices}
        switcherByDevice={switcherByDevice}
        canOperate={canOperate}
        canAdmin={canAdmin}
        onSelectPreview={onSelectPreview}
        onSelectProgram={onSelectProgram}
        onCut={onCut}
        onCreateDemoSwitcher={onCreateDemoSwitcher}
      />

      <VirtualButtonPanel
        devices={devices}
        portsByDevice={portsByDevice}
        crosspointsByDevice={crosspointsByDevice}
        salvos={salvos}
        canOperate={canOperate}
        onRoute={onRoute}
        onToggleLock={onToggleLock}
        onExecuteSalvo={onExecuteSalvo}
      />

      {devices
        .filter((d) => d.capabilities.includes('IntercomPanelControl'))
        .map((d) => (
          <IntercomPanelView
            key={d.id}
            device={d}
            state={intercomByDevice?.[d.id] ?? null}
            onStateChange={(next) => onIntercomStateChange?.(d.id, next)}
            canOperate={canOperate}
          />
        ))}
    </div>
  );
}
