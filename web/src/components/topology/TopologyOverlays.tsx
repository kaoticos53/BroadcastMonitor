import { apiClient } from '../../services/apiClient';
import type { usePortTelemetryHover } from '../../hooks/usePortTelemetryHover';
import type {
  DeviceBlueprint,
  DeviceSummary,
  DrcFinding,
  PortLabelMode,
  SetPortLabelRequest,
  SetTakeModeRequest,
  SignalProbeResult,
  TopologyDrcReport,
  TopologyEdge,
  TopologyNodePosition,
} from '../../types/broadcast';
import { PortSignalTooltip } from '../PortSignalTooltip';
import {
  TopologyContextMenu,
  type ContextRole,
  type TopologyContextTarget,
} from '../TopologyContextMenu';
import { AutoBusPatchModal } from './AutoBusPatchModal';
import { CanvasQuickAddMenu, type QuickAddSelection } from './CanvasQuickAddMenu';
import { DrcReportDrawer } from './DrcReportDrawer';
import type { InputPortDisplay, OutputPortDisplay } from './types';

interface TopologyOverlaysProps {
  kioskMode: boolean;
  canEdit: boolean;
  activeTopologyId: string;
  effectiveRole: ContextRole;
  quickAddMenu: { screenX: number; screenY: number; flowX: number; flowY: number } | null;
  unplacedDevices: DeviceSummary[];
  contextMenu: { x: number; y: number; target: TopologyContextTarget } | null;
  devicesById: Map<string, DeviceSummary>;
  drcOpen: boolean;
  drcLoading: boolean;
  drcReport: TopologyDrcReport | null;
  drcError: string | null;
  autoBusOpen: boolean;
  allNodePositions: TopologyNodePosition[];
  portsDisplayByDevice: Map<string, { allInputs: InputPortDisplay[]; allOutputs: OutputPortDisplay[] }>;
  blueprintsByDeviceId: Map<string, DeviceBlueprint>;
  portHover: ReturnType<typeof usePortTelemetryHover>;
  onCloseQuickAdd: () => void;
  onQuickAddSelect: (sel: QuickAddSelection, flowX: number, flowY: number) => void;
  onCloseContextMenu: () => void;
  onSelectNodeForProbe: (nodeId: string, result: SignalProbeResult) => void;
  onTracePort: (nodeId: string, portIndex: number, isOutputPort: boolean, level: string) => void;
  onQuickSetPortLabel?: (deviceId: string, payload: SetPortLabelRequest) => Promise<void>;
  onQuickConfigurePortLabel?: (
    deviceId: string,
    payload: {
      direction: 'Input' | 'Output';
      portIndex: number;
      level: string;
      fixedLabel: string | null;
      mode: PortLabelMode;
      syncToHardware?: boolean;
    },
  ) => Promise<void>;
  onQuickToggleLock?: (
    deviceId: string,
    destinationIndex: number,
    isLocked: boolean,
    level: string,
    forceUnlock?: boolean,
  ) => Promise<void>;
  onQuickSetTakeMode?: (deviceId: string, payload: SetTakeModeRequest) => Promise<void>;
  onOpenVideohubSetup?: (deviceId: string) => void;
  onInspectDevice: (deviceId: string) => void;
  onRefreshDrc: () => void;
  onCloseDrc: () => void;
  onNavigateDrcFinding: (finding: DrcFinding) => void;
  onCloseAutoBus: () => void;
  onApplyAutoBusEdges: (newEdges: TopologyEdge[]) => void;
}

export function TopologyOverlays({
  kioskMode,
  canEdit,
  activeTopologyId,
  effectiveRole,
  quickAddMenu,
  unplacedDevices,
  contextMenu,
  devicesById,
  drcOpen,
  drcLoading,
  drcReport,
  drcError,
  autoBusOpen,
  allNodePositions,
  portsDisplayByDevice,
  blueprintsByDeviceId,
  portHover,
  onCloseQuickAdd,
  onQuickAddSelect,
  onCloseContextMenu,
  onSelectNodeForProbe,
  onTracePort,
  onQuickSetPortLabel,
  onQuickConfigurePortLabel,
  onQuickToggleLock,
  onQuickSetTakeMode,
  onOpenVideohubSetup,
  onInspectDevice,
  onRefreshDrc,
  onCloseDrc,
  onNavigateDrcFinding,
  onCloseAutoBus,
  onApplyAutoBusEdges,
}: TopologyOverlaysProps) {
  if (kioskMode) return null;

  return (
    <>
      {quickAddMenu && canEdit && (
        <CanvasQuickAddMenu
          screenX={quickAddMenu.screenX}
          screenY={quickAddMenu.screenY}
          flowX={quickAddMenu.flowX}
          flowY={quickAddMenu.flowY}
          unplacedDevices={unplacedDevices}
          onClose={onCloseQuickAdd}
          onSelect={onQuickAddSelect}
        />
      )}

      {contextMenu && (
        <TopologyContextMenu
          x={contextMenu.x}
          y={contextMenu.y}
          target={contextMenu.target}
          role={effectiveRole}
          onClose={onCloseContextMenu}
          onProbePort={async (target) => {
            const result = await apiClient.probeTopologyPoint(activeTopologyId, {
              nodeId: target.deviceId,
              portIndex: target.portIndex,
              direction: target.direction === 'Input' ? 'in' : 'out',
              level: target.level,
            });
            onSelectNodeForProbe(target.deviceId, result);
          }}
          onTracePort={(target) => {
            onTracePort(
              target.deviceId,
              target.portIndex,
              target.direction === 'Output',
              target.level,
            );
          }}
          onRenameLabel={async (target, nextLabel) => {
            if (!onQuickSetPortLabel) return;
            await onQuickSetPortLabel(target.deviceId, {
              direction: target.direction,
              index: target.portIndex,
              label: nextLabel,
              level: target.level,
            });
          }}
          onConfigurePortLabel={
            onQuickConfigurePortLabel
              ? async (target, fixedLabel, mode) => {
                  const dev = devicesById.get(target.deviceId);
                  await onQuickConfigurePortLabel(target.deviceId, {
                    direction: target.direction,
                    portIndex: target.portIndex,
                    level: target.level,
                    fixedLabel,
                    mode,
                    syncToHardware: Boolean(
                      fixedLabel && dev?.capabilities.includes('RouterConfigurationControl'),
                    ),
                  });
                }
              : undefined
          }
          onToggleLock={async (target, isLocked, forceUnlock) => {
            if (!onQuickToggleLock) return;
            await onQuickToggleLock(
              target.deviceId,
              target.portIndex,
              isLocked,
              target.level,
              forceUnlock,
            );
          }}
          onToggleTakeMode={async (target) => {
            if (!onQuickSetTakeMode) return;
            await onQuickSetTakeMode(target.deviceId, { enabled: !target.takeMode });
          }}
          onOpenInternalSetup={(deviceId) => onOpenVideohubSetup?.(deviceId)}
          onOpenOperations={(deviceId) => onInspectDevice(deviceId)}
        />
      )}

      <DrcReportDrawer
        open={drcOpen}
        loading={drcLoading}
        report={drcReport}
        error={drcError}
        onRefresh={onRefreshDrc}
        onClose={onCloseDrc}
        onNavigateFinding={(f) => onNavigateDrcFinding(f)}
      />

      {canEdit && (
        <AutoBusPatchModal
          open={autoBusOpen}
          nodes={allNodePositions}
          portsDisplayByDevice={portsDisplayByDevice}
          blueprintsByDeviceId={blueprintsByDeviceId}
          onClose={onCloseAutoBus}
          onApplyEdges={onApplyAutoBusEdges}
        />
      )}

      <PortSignalTooltip
        open={portHover.open}
        loading={portHover.loading}
        error={portHover.error}
        anchor={portHover.anchor}
        snapshot={portHover.snapshot}
        onMouseEnter={portHover.onTooltipMouseEnter}
        onMouseLeave={portHover.onTooltipMouseLeave}
        onPinInInspector={(snapshot) => {
          portHover.dismiss();
          void apiClient
            .probeTopologyPoint(activeTopologyId, {
              nodeId: snapshot.nodeId,
              portIndex: snapshot.portIndex,
              direction: snapshot.direction,
              level: snapshot.level,
            })
            .then((result) => onSelectNodeForProbe(snapshot.nodeId, result))
            .catch(() => {});
        }}
      />
    </>
  );
}
