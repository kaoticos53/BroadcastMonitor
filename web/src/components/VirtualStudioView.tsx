import { useEffect } from 'react';
import type {
  AuthStatus,
  Crosspoint,
  DeviceSummary,
  ResolvedPortLabel,
  RouterPort,
  RoutingSalvo,
  SalvoExecutionResult,
  SendUmdRequest,
  SignalEssence,
  SwitcherState,
  UmdUpdate,
} from '../types/broadcast';
import { MultiviewerWallPanel } from './MultiviewerWallPanel';
import { VirtualButtonPanel } from './VirtualButtonPanel';
import { VirtualSwitcherPanel } from './VirtualSwitcherPanel';

interface VirtualStudioViewProps {
  devices: DeviceSummary[];
  portsByDevice: Record<string, RouterPort[]>;
  crosspointsByDevice: Record<string, Crosspoint[]>;
  talliesByDevice: Record<string, UmdUpdate[]>;
  switcherByDevice: Record<string, SwitcherState>;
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
}

export function VirtualStudioView({
  devices,
  portsByDevice,
  crosspointsByDevice,
  talliesByDevice,
  switcherByDevice,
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
    </div>
  );
}
