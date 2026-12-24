import { Handle, Position, type NodeProps } from '@xyflow/react';
import {
  BANK_SIZE,
  DEV_IN_HANDLE,
  DEV_OUT_HANDLE,
  LARGE_NODE_PORT_THRESHOLD,
  PORT_GROUP_META,
  formatPortConnectorPill,
  formatSerialDirPill,
  levelFromGroup,
  type AnyFlowNode,
} from './types';

export function EquipmentBlockNode({ data, selected }: NodeProps<AnyFlowNode>) {
  const classes = [
    'flow-node',
    'flow-node-device',
    'bc-equip-block',
    `flow-node-${data.health}`,
    data.isRootCause ? 'flow-node-root-cause' : '',
    data.isImpacted ? 'flow-node-impacted' : '',
    data.isTraced ? 'flow-node-traced' : '',
    data.isDimmed ? 'flow-node-dimmed' : '',
    selected ? 'flow-node-selected' : '',
  ]
    .filter(Boolean)
    .join(' ');

  const hasAnyPorts = data.inputPorts.length > 0 || data.outputPorts.length > 0;
  const showBankBar = data.totalPortCount >= LARGE_NODE_PORT_THRESHOLD;
  const brandText = (data.brand || '').trim() || 'BROADCAST';
  const modelText = (data.model || '').trim() || data.protocol || data.deviceId;

  return (
    <div className={classes}>
      {/* ZONE 1: CABECERA (Nombre / Función + Rack + Patch/U + indicador subdiagrama) */}
      <div className="bc-equip-header">
        <Handle
          type="target"
          position={Position.Left}
          id={DEV_IN_HANDLE}
          className="flow-handle flow-handle-device"
          title="Device-level input (Power / Control / Generic)"
        />
        <div className="bc-equip-header-top">
          <div className="flow-node-header">
            <span className={`flow-status-dot flow-status-${data.health}`} />
            <span className="flow-node-title bc-equip-title">{data.name}</span>
          </div>

          <div className="bc-equip-badges">
            {data.rackLocation && (
              <span className="bc-loc-badge bc-loc-rack mono" title="Ubicación de Rack">
                {data.rackLocation}
              </span>
            )}
            {data.patchPanelRef && (
              <span className="bc-loc-badge bc-loc-patch mono" title="Patch Panel / Posición U">
                {data.patchPanelRef}
              </span>
            )}
            {data.childTopologyId && data.onDrillDown && (
              <button
                type="button"
                className="bc-subdiagram-btn nodrag nopan"
                title={`Abrir subdiagrama: ${data.childTopologyId}`}
                onClick={(e) => {
                  e.stopPropagation();
                  data.onDrillDown?.(data.childTopologyId!, data.deviceId);
                }}
              >
                ⊞
              </button>
            )}
          </div>
        </div>

        {(data.activeAlarms > 0 || data.isRootCause || data.isImpacted || data.takeMode || data.lockedRoutesCount > 0) && (
          <div className="bc-equip-status-strip">
            {data.activeAlarms > 0 && (
              <span className={`badge ${data.criticalAlarms > 0 ? 'badge-critical' : 'badge-warning'}`}>
                {data.activeAlarms} ALM
              </span>
            )}
            {data.isRootCause && <span className="badge badge-critical">ROOT</span>}
            {!data.isRootCause && data.isImpacted && <span className="badge badge-warning">UPSTREAM</span>}
            {data.takeMode && <span className="overlay-chip">TAKE</span>}
            {data.lockedRoutesCount > 0 && (
              <span className="overlay-chip">{data.lockedRoutesCount}🔒</span>
            )}
            {data.tallyStates.length > 0 && (
              <span className="overlay-chip tally-leds" title="Active tally states">
                {data.tallyStates.slice(0, 6).map((state, idx) => (
                  <span key={idx} className={`tally-led tally-led-${state.toLowerCase()}`} />
                ))}
              </span>
            )}
          </div>
        )}

        <Handle
          type="source"
          position={Position.Right}
          id={DEV_OUT_HANDLE}
          className="flow-handle flow-handle-device"
          title="Device-level output (Power / Control / Generic)"
        />
      </div>

      {showBankBar && data.onChangePortFilter && (
        <div className="flow-bank-bar">
          <button
            type="button"
            className={`flow-bank-btn nodrag nopan ${data.activePortFilter === 'all' ? 'flow-bank-btn-active' : ''}`}
            onClick={(e) => {
              e.stopPropagation();
              data.onChangePortFilter?.(data.deviceId, 'all');
            }}
          >
            All ({data.totalPortCount})
          </button>
          <button
            type="button"
            className={`flow-bank-btn nodrag nopan ${data.activePortFilter === 'connected' ? 'flow-bank-btn-active' : ''}`}
            onClick={(e) => {
              e.stopPropagation();
              data.onChangePortFilter?.(data.deviceId, 'connected');
            }}
          >
            Conn
          </button>
          {Array.from({ length: data.videoBankCount }, (_, bankIdx) => {
            const key = `bank-${bankIdx}`;
            const start = bankIdx * BANK_SIZE + 1;
            const end = (bankIdx + 1) * BANK_SIZE;
            return (
              <button
                key={key}
                type="button"
                className={`flow-bank-btn nodrag nopan ${data.activePortFilter === key ? 'flow-bank-btn-active' : ''}`}
                onClick={(e) => {
                  e.stopPropagation();
                  data.onChangePortFilter?.(data.deviceId, key);
                }}
              >
                {start}–{end}
              </button>
            );
          })}
        </div>
      )}

      {/* ZONE 2: LATERALES (Entradas izquierda, Salidas derecha, agrupadas, libres = NC) */}
      {hasAnyPorts && (
        <div className="flow-ports-section bc-equip-ports">
          <div className="flow-ports-heading">
            <span>IN / RX ({data.inputPorts.length})</span>
            <span>OUT / TX ({data.outputPorts.length})</span>
          </div>
          {PORT_GROUP_META.map(({ key: groupKey, title }) => {
            const groupInputs = data.inputPorts.filter((p) => p.group === groupKey);
            const groupOutputs = data.outputPorts.filter((p) => p.group === groupKey);
            const groupRowCount = Math.max(groupInputs.length, groupOutputs.length);
            if (groupRowCount === 0) return null;

            return (
              <div key={groupKey} className="flow-port-group">
                <div className="flow-port-group-title bc-port-group-title">{title}</div>
                {Array.from({ length: groupRowCount }, (_, idx) => {
                  const inPort = groupInputs[idx];
                  const outPort = groupOutputs[idx];
                  const inHw = formatPortConnectorPill(inPort?.hardwareStatus, inPort?.mediaType);
                  const outHw = formatPortConnectorPill(outPort?.hardwareStatus, outPort?.mediaType);
                  const outDir = formatSerialDirPill(outPort?.serialDirection);
                  const isOwnedLock = outPort?.lockOwnership === 'Owned';
                  const isOtherLock =
                    outPort?.lockOwnership === 'LockedByOther' || (outPort?.isLocked && !isOwnedLock);

                  const inIsUnconnected = inPort && inPort.isConnected === false;
                  const outIsUnconnected = outPort && outPort.isConnected === false;

                  return (
                    <div key={`${groupKey}-${idx}`} className="flow-port-row">
                      <div
                        className={`flow-port-cell flow-port-cell-in ${
                          inPort ? (inIsUnconnected ? 'bc-port-nc' : '') : 'flow-port-empty'
                        }`}
                        title={
                          inPort
                            ? `IN ${inPort.index + 1}: ${inPort.label}${
                                inIsUnconnected ? ' [NC - No conectado]' : ''
                              }${inPort.hardwareStatus ? ` [${inPort.hardwareStatus}]` : ''}`
                            : undefined
                        }
                        onClick={
                          inPort && data.onPortClick && inPort.group === 'video'
                            ? (e) => {
                                e.stopPropagation();
                                data.onPortClick?.(data.deviceId, inPort.index, false);
                              }
                            : undefined
                        }
                        onMouseEnter={
                          inPort && data.onPortHoverStart
                            ? (e) =>
                                data.onPortHoverStart?.(
                                  {
                                    nodeId: data.deviceId,
                                    portIndex: inPort.index,
                                    direction: 'in',
                                    level: levelFromGroup(inPort.group),
                                  },
                                  { x: e.clientX, y: e.clientY },
                                )
                            : undefined
                        }
                        onMouseLeave={
                          inPort && data.onPortHoverEnd ? () => data.onPortHoverEnd?.() : undefined
                        }
                        onContextMenu={
                          inPort && data.onPortContextMenu
                            ? (e) => {
                                e.preventDefault();
                                e.stopPropagation();
                                data.onPortContextMenu?.(e, {
                                  deviceId: data.deviceId,
                                  portIndex: inPort.index,
                                  portLabel: inPort.label,
                                  direction: 'Input',
                                  group: inPort.group,
                                  portLabelMode: inPort.labelMode,
                                  isLocked: false,
                                });
                              }
                            : undefined
                        }
                      >
                        {inPort && (
                          <>
                            <Handle
                              type="target"
                              position={Position.Left}
                              id={inPort.handleId}
                              className={`flow-handle flow-handle-port flow-handle-in ${
                                inIsUnconnected ? 'bc-handle-nc' : ''
                              }`}
                            />
                            <span className="flow-port-index mono">{inPort.index + 1}</span>
                            {inPort.tallyColor && (
                              <span
                                className={`tally-led tally-led-${inPort.tallyColor.toLowerCase()}`}
                              />
                            )}
                            <span className="flow-port-label">{inPort.label}</span>
                            {inIsUnconnected ? (
                              <span className="bc-nc-pill mono" title="Puerto libre (Not Connected)">
                                NC
                              </span>
                            ) : (inPort.group === 'video' || inPort.group === 'monitoring') &&
                              (inPort.isLostOrImpacted ? (
                                <span className="flow-port-los-tag" title="Sin señal o impacto aguas arriba">
                                  Sin señal
                                </span>
                              ) : inPort.liveSignalName ? (
                                <span
                                  className="flow-port-traced-tag"
                                  title={`Señal entrante: ${inPort.liveSignalName}`}
                                >
                                  ← {inPort.liveSignalName}
                                </span>
                              ) : null)}
                            {inHw && (
                              <span className={`port-hw-pill ${inHw.cls}`} title={inHw.title}>
                                {inHw.text}
                              </span>
                            )}
                          </>
                        )}
                      </div>

                      <div
                        className={`flow-port-cell flow-port-cell-out ${
                          outPort ? (outIsUnconnected ? 'bc-port-nc' : '') : 'flow-port-empty'
                        }`}
                        title={
                          outPort
                            ? `OUT ${outPort.index + 1}: ${outPort.label}${
                                outIsUnconnected ? ' [NC - No conectado]' : ''
                              }${outPort.routedSourceLabel ? ` ← ${outPort.routedSourceLabel}` : ''}${
                                outPort.isLocked ? ` (${isOwnedLock ? 'Owned Lock O' : 'Locked L'})` : ''
                              }`
                            : undefined
                        }
                        onClick={
                          outPort && data.onPortClick && outPort.group === 'video'
                            ? (e) => {
                                e.stopPropagation();
                                data.onPortClick?.(data.deviceId, outPort.index, true);
                              }
                            : undefined
                        }
                        onMouseEnter={
                          outPort && data.onPortHoverStart
                            ? (e) =>
                                data.onPortHoverStart?.(
                                  {
                                    nodeId: data.deviceId,
                                    portIndex: outPort.index,
                                    direction: 'out',
                                    level: levelFromGroup(outPort.group),
                                  },
                                  { x: e.clientX, y: e.clientY },
                                )
                            : undefined
                        }
                        onMouseLeave={
                          outPort && data.onPortHoverEnd ? () => data.onPortHoverEnd?.() : undefined
                        }
                        onContextMenu={
                          outPort && data.onPortContextMenu
                            ? (e) => {
                                e.preventDefault();
                                e.stopPropagation();
                                data.onPortContextMenu?.(e, {
                                  deviceId: data.deviceId,
                                  portIndex: outPort.index,
                                  portLabel: outPort.label,
                                  direction: 'Output',
                                  group: outPort.group,
                                  portLabelMode: outPort.labelMode,
                                  isLocked: Boolean(outPort.isLocked),
                                  lockOwnership: outPort.lockOwnership,
                                });
                              }
                            : undefined
                        }
                      >
                        {outPort && (
                          <>
                            {isOwnedLock && (
                              <span className="flow-port-lock-owned" title="Owned by this client (O)">
                                O
                              </span>
                            )}
                            {isOtherLock && (
                              <span className="flow-port-lock-other" title="Locked by another client (L)">
                                L
                              </span>
                            )}
                            {outDir && (
                              <span className={`port-dir-pill ${outDir.cls}`}>{outDir.text}</span>
                            )}
                            {outHw && (
                              <span className={`port-hw-pill ${outHw.cls}`} title={outHw.title}>
                                {outHw.text}
                              </span>
                            )}
                            {outIsUnconnected && !outPort.isSignalOrigin ? (
                              <span className="bc-nc-pill mono" title="Puerto libre (Not Connected)">
                                NC
                              </span>
                            ) : (outPort.group === 'video' || outPort.group === 'monitoring') &&
                              (outPort.isLostOrImpacted ? (
                                <span className="flow-port-los-tag" title="Sin señal o impacto aguas arriba">
                                  Sin señal
                                </span>
                              ) : outPort.liveSignalName ? (
                                <span
                                  className="flow-port-traced-tag"
                                  title={
                                    outPort.isSignalOrigin
                                      ? `Fuente de señal: ${outPort.liveSignalName}`
                                      : `Señal saliente: ${outPort.liveSignalName}`
                                  }
                                >
                                  {outPort.isSignalOrigin ? '●' : '→'} {outPort.liveSignalName}
                                </span>
                              ) : null)}
                            <span className="flow-port-label">{outPort.label}</span>
                            <span className="flow-port-index mono">{outPort.index + 1}</span>
                            <Handle
                              type="source"
                              position={Position.Right}
                              id={outPort.handleId}
                              className={`flow-handle flow-handle-port flow-handle-out ${
                                outIsUnconnected ? 'bc-handle-nc' : ''
                              }`}
                            />
                          </>
                        )}
                      </div>
                    </div>
                  );
                })}
              </div>
            );
          })}
        </div>
      )}

      {/* ZONE 3: PIE (Marca | Modelo) */}
      <div className="bc-equip-footer">
        <span className="bc-equip-brand mono" title={`Marca: ${brandText}`}>
          {brandText}
        </span>
        <span className="bc-equip-model mono" title={`Modelo: ${modelText}`}>
          {modelText}
        </span>
      </div>
    </div>
  );
}
