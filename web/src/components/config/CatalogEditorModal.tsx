import { useEffect, useMemo, useState, type FormEvent } from 'react';
import { apiClient } from '../../services/apiClient';
import type {
  ControlTransportKind,
  DeviceBlueprint,
  DeviceRole,
  PortBlueprint,
  PortMediaType,
  RouterPortDirection,
} from '../../types/broadcast';
import { formatPortMediaLabel } from '../../utils/portMedia';
import { JsonEditorModal } from '../common/JsonEditorModal';

interface CatalogEditorModalProps {
  open: boolean;
  initialCatalog: DeviceBlueprint[];
  onClose: () => void;
  onSaved: () => Promise<void>;
}

const ROLES: DeviceRole[] = [
  'Production',
  'Mcr',
  'Ingest',
  'Playout',
  'Distribution',
  'Infrastructure',
];

const TRANSPORTS: ControlTransportKind[] = [
  'Tcp',
  'Udp',
  'Serial',
  'HttpRest',
  'WebSocket',
  'Snmp',
  'Virtual',
];

const MEDIA_TYPES: PortMediaType[] = [
  'Sdi3G',
  'Sdi6G',
  'Sdi12G',
  'OpticalSdi',
  'FiberSt2110',
  'AesAudio',
  'Madi',
  'Dante',
  'EthernetControl',
  'Rs422',
  'Rs232',
  'TslUmd',
  'Gpi',
  'Genlock',
  'Ptp',
  'UsbVideo',
  'AcPower',
  'Generic',
];

const EMPTY_BLUEPRINT: DeviceBlueprint = {
  id: 'custom-device',
  name: 'Nuevo Equipo Broadcast',
  role: 'Production',
  driverType: 'SimulatedTelemetry',
  controlTransport: 'Tcp',
  defaultPort: 9990,
  controlProtocol: 'TCP/IP',
  description: '',
  defaultSettingsJson: '{}',
  ports: [
    {
      index: 0,
      label: 'SDI IN 1',
      direction: 'Input',
      mediaType: 'Sdi3G',
      acceptedMediaTypes: ['Sdi3G', 'Sdi6G', 'Sdi12G'],
    },
    {
      index: 0,
      label: 'SDI OUT 1',
      direction: 'Output',
      mediaType: 'Sdi3G',
      acceptedMediaTypes: ['Sdi3G', 'Sdi6G', 'Sdi12G'],
    },
  ],
};

function isControlMedia(m: PortMediaType): boolean {
  return (
    m === 'EthernetControl' ||
    m === 'Rs232' ||
    m === 'Rs422' ||
    m === 'TslUmd' ||
    m === 'Gpi' ||
    m === 'Ptp'
  );
}

export function CatalogEditorModal({
  open,
  initialCatalog,
  onClose,
  onSaved,
}: CatalogEditorModalProps) {
  const [catalog, setCatalog] = useState<DeviceBlueprint[]>(initialCatalog);
  const [search, setSearch] = useState('');
  const [selectedId, setSelectedId] = useState<string>('');
  const [draft, setDraft] = useState<DeviceBlueprint>(EMPTY_BLUEPRINT);
  const [expandedPortIdx, setExpandedPortIdx] = useState<number | null>(null);
  const [jsonEditorOpen, setJsonEditorOpen] = useState(false);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);

  useEffect(() => {
    setCatalog(initialCatalog);
  }, [initialCatalog]);

  useEffect(() => {
    if (!open) return;
    setError(null);
    setNotice(null);
    if (catalog.length > 0 && !selectedId) {
      setSelectedId(catalog[0].id);
      setDraft(structuredClone(catalog[0]));
      setExpandedPortIdx(catalog[0].ports && catalog[0].ports.length > 0 ? 0 : null);
    }
  }, [open, catalog, selectedId]);

  const filteredCatalog = useMemo(() => {
    const q = search.trim().toLowerCase();
    if (!q) return catalog;
    return catalog.filter(
      (bp) =>
        bp.name.toLowerCase().includes(q) ||
        bp.id.toLowerCase().includes(q) ||
        bp.driverType.toLowerCase().includes(q) ||
        bp.role.toLowerCase().includes(q),
    );
  }, [catalog, search]);

  if (!open) return null;

  const handleSelect = (bp: DeviceBlueprint) => {
    setSelectedId(bp.id);
    setDraft(structuredClone(bp));
    setExpandedPortIdx(bp.ports && bp.ports.length > 0 ? 0 : null);
    setError(null);
    setNotice(null);
  };

  const handleNew = () => {
    const fresh = {
      ...structuredClone(EMPTY_BLUEPRINT),
      id: `custom-device-${Date.now().toString().slice(-4)}`,
    };
    setSelectedId('');
    setDraft(fresh);
    setExpandedPortIdx(0);
    setError(null);
    setNotice(null);
  };

  const handleClone = () => {
    const cloned = structuredClone(draft);
    cloned.id = `${draft.id}-copy`.slice(0, 64);
    cloned.name = `${draft.name} (Copia)`;
    setSelectedId('');
    setDraft(cloned);
    setError(null);
    setNotice('Plantilla clonada; ajusta el ID y pulsa Guardar.');
  };

  const updatePort = (idx: number, patch: Partial<PortBlueprint>) => {
    setDraft((prev) => {
      const nextPorts = [...(prev.ports ?? [])];
      nextPorts[idx] = { ...nextPorts[idx], ...patch };
      return { ...prev, ports: nextPorts };
    });
  };

  const toggleAcceptedMedia = (portIdx: number, media: PortMediaType) => {
    const port = (draft.ports ?? [])[portIdx];
    if (!port) return;
    const current =
      port.acceptedMediaTypes && port.acceptedMediaTypes.length > 0
        ? port.acceptedMediaTypes
        : [port.mediaType];
    const exists = current.includes(media);
    const next = exists ? current.filter((m) => m !== media) : [...current, media];
    updatePort(portIdx, {
      acceptedMediaTypes: next.length > 0 ? next : [port.mediaType],
    });
  };

  const applyPortRulesToSiblings = (sourceIdx: number) => {
    const ports = draft.ports ?? [];
    const src = ports[sourceIdx];
    if (!src) return;
    setDraft((prev) => ({
      ...prev,
      ports: (prev.ports ?? []).map((p) =>
        p.direction === src.direction && p.mediaType === src.mediaType
          ? {
              ...p,
              acceptedMediaTypes: src.acceptedMediaTypes ? [...src.acceptedMediaTypes] : [src.mediaType],
              allowedProtocols: src.allowedProtocols ? [...src.allowedProtocols] : src.allowedProtocols,
              protocolName: src.protocolName ?? p.protocolName,
            }
          : p,
      ),
    }));
    setNotice(`Reglas aplicadas a todos los puertos ${src.direction} (${formatPortMediaLabel(src.mediaType) || src.mediaType}).`);
  };

  const handleAddPort = (direction: RouterPortDirection) => {
    setDraft((prev) => {
      const ports = prev.ports ?? [];
      const sameDirCount = ports.filter((p) => p.direction === direction).length;
      const newPort: PortBlueprint = {
        index: sameDirCount,
        label: direction === 'Input' ? `IN ${sameDirCount + 1}` : `OUT ${sameDirCount + 1}`,
        direction,
        mediaType: 'Sdi3G',
        acceptedMediaTypes: ['Sdi3G'],
      };
      setExpandedPortIdx(ports.length);
      return { ...prev, ports: [...ports, newPort] };
    });
  };

  const handleRemovePort = (idx: number) => {
    setDraft((prev) => ({
      ...prev,
      ports: (prev.ports ?? []).filter((_, i) => i !== idx),
    }));
    if (expandedPortIdx === idx) {
      setExpandedPortIdx(null);
    } else if (expandedPortIdx !== null && expandedPortIdx > idx) {
      setExpandedPortIdx(expandedPortIdx - 1);
    }
  };

  const handleSave = async (e: FormEvent) => {
    e.preventDefault();
    setSaving(true);
    setError(null);
    setNotice(null);
    try {
      const id = draft.id.trim();
      const saved = await apiClient.saveCatalogBlueprint(id, {
        ...draft,
        id,
        name: draft.name.trim(),
        driverType: draft.driverType.trim(),
        controlProtocol: draft.controlProtocol.trim(),
      });
      setSelectedId(saved.id);
      setDraft(structuredClone(saved));
      await onSaved();
      setNotice(`Plantilla '${saved.name}' guardada.`);
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setSaving(false);
    }
  };

  const handleDelete = async () => {
    if (!selectedId) return;
    if (!window.confirm(`¿Eliminar la plantilla '${draft.name}' (${selectedId})?`)) return;
    setSaving(true);
    setError(null);
    try {
      await apiClient.deleteCatalogBlueprint(selectedId);
      setSelectedId('');
      setExpandedPortIdx(null);
      await onSaved();
      setNotice(`Plantilla '${selectedId}' eliminada.`);
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setSaving(false);
    }
  };

  const ports = draft.ports ?? [];

  return (
    <div
      className="modal-backdrop"
      role="dialog"
      aria-modal="true"
      aria-label="Editor de Plantillas de Equipos"
    >
      <div className="modal-card catalog-editor-modal">
        <div className="catalog-editor-header">
          <div>
            <h2>Editor de Plantillas de Equipos</h2>
            <p className="muted-xs">
              Configura señales admitidas por puerto y protocolos permitidos en enlaces de control.
            </p>
          </div>
          <div className="catalog-editor-header-actions">
            <button type="button" className="btn btn-primary btn-sm" onClick={handleNew}>
              + Nueva Plantilla
            </button>
            <button type="button" className="btn btn-secondary btn-sm" onClick={onClose}>
              Cerrar
            </button>
          </div>
        </div>

        {error && <p className="inline-error">{error}</p>}
        {notice && <p className="inline-notice">{notice}</p>}

        <div className="catalog-editor-body">
          {/* Left pane: searchable template catalog */}
          <aside className="catalog-sidebar">
            <input
              type="search"
              className="catalog-search-input"
              placeholder={`Buscar en ${catalog.length} plantillas…`}
              value={search}
              onChange={(e) => setSearch(e.target.value)}
            />
            <div className="catalog-list">
              {filteredCatalog.map((bp) => {
                const isSelected = selectedId === bp.id;
                return (
                  <button
                    key={bp.id}
                    type="button"
                    className={`catalog-list-item ${isSelected ? 'is-selected' : ''}`}
                    onClick={() => handleSelect(bp)}
                  >
                    <div className="catalog-list-title">{bp.name}</div>
                    <div className="catalog-list-meta mono">
                      <span>{bp.role}</span>
                      <span>·</span>
                      <span>{bp.driverType}</span>
                      <span>·</span>
                      <span>{(bp.ports ?? []).length}p</span>
                    </div>
                  </button>
                );
              })}
              {filteredCatalog.length === 0 && (
                <p className="muted-xs" style={{ padding: '0.75rem' }}>
                  Sin coincidencias.
                </p>
              )}
            </div>
          </aside>

          {/* Right pane: structured editor */}
          <form className="catalog-editor-form" onSubmit={(e) => void handleSave(e)}>
            <div className="catalog-editor-scroll">
              <div className="catalog-section-head">
                <h3>{selectedId ? `Plantilla: ${selectedId}` : 'Nueva Plantilla'}</h3>
                <button type="button" className="btn btn-secondary btn-xs" onClick={handleClone}>
                  Clonar esta plantilla
                </button>
              </div>

              <div className="catalog-meta-grid">
                <label>
                  ID (slug)
                  <input
                    type="text"
                    required
                    value={draft.id}
                    onChange={(e) => setDraft((p) => ({ ...p, id: e.target.value }))}
                  />
                </label>
                <label>
                  Nombre visible
                  <input
                    type="text"
                    required
                    value={draft.name}
                    onChange={(e) => setDraft((p) => ({ ...p, name: e.target.value }))}
                  />
                </label>
                <label>
                  Rol
                  <select
                    value={draft.role}
                    onChange={(e) => setDraft((p) => ({ ...p, role: e.target.value as DeviceRole }))}
                  >
                    {ROLES.map((r) => (
                      <option key={r} value={r}>
                        {r}
                      </option>
                    ))}
                  </select>
                </label>

                <label>
                  Driver Type
                  <input
                    type="text"
                    required
                    value={draft.driverType}
                    onChange={(e) => setDraft((p) => ({ ...p, driverType: e.target.value }))}
                  />
                </label>
                <label>
                  Transporte
                  <select
                    value={draft.controlTransport}
                    onChange={(e) =>
                      setDraft((p) => ({
                        ...p,
                        controlTransport: e.target.value as ControlTransportKind,
                      }))
                    }
                  >
                    {TRANSPORTS.map((t) => (
                      <option key={t} value={t}>
                        {t}
                      </option>
                    ))}
                  </select>
                </label>
                <label>
                  Puerto TCP/UDP
                  <input
                    type="number"
                    value={draft.defaultPort}
                    onChange={(e) =>
                      setDraft((p) => ({ ...p, defaultPort: Number(e.target.value) || 0 }))
                    }
                  />
                </label>
              </div>

              <div className="catalog-meta-grid-2">
                <label>
                  Protocolo de control principal
                  <input
                    type="text"
                    required
                    value={draft.controlProtocol}
                    onChange={(e) => setDraft((p) => ({ ...p, controlProtocol: e.target.value }))}
                  />
                </label>
                <div className="catalog-field-group">
                  <span className="catalog-field-label">Settings JSON por defecto</span>
                  <div className="catalog-select-row">
                    <input
                      type="text"
                      className="mono"
                      value={draft.defaultSettingsJson ?? ''}
                      onChange={(e) =>
                        setDraft((p) => ({ ...p, defaultSettingsJson: e.target.value }))
                      }
                      style={{ flex: '1 1 auto', minWidth: 0 }}
                    />
                    <button
                      type="button"
                      className="btn btn-secondary btn-xs"
                      onClick={() => setJsonEditorOpen(true)}
                    >
                      {'{ }'} JSON
                    </button>
                  </div>
                </div>
              </div>

              <div className="catalog-ports-header">
                <strong>Puertos físicos y compatibilidad ({ports.length})</strong>
                <div style={{ display: 'flex', gap: '0.4rem' }}>
                  <button
                    type="button"
                    className="btn btn-secondary btn-xs"
                    onClick={() => handleAddPort('Input')}
                  >
                    + Entrada
                  </button>
                  <button
                    type="button"
                    className="btn btn-secondary btn-xs"
                    onClick={() => handleAddPort('Output')}
                  >
                    + Salida
                  </button>
                </div>
              </div>

              <div className="catalog-ports-table">
                {ports.map((port, idx) => {
                  const accepted =
                    port.acceptedMediaTypes && port.acceptedMediaTypes.length > 0
                      ? port.acceptedMediaTypes
                      : [port.mediaType];
                  const isControl = accepted.some(isControlMedia);
                  const isExpanded = expandedPortIdx === idx;
                  const acceptedSummary = accepted
                    .map((m) => formatPortMediaLabel(m) || m)
                    .join(', ');
                  const protoSummary = (
                    port.allowedProtocols ?? (port.protocolName ? [port.protocolName] : [])
                  ).join(', ');

                  return (
                    <div
                      key={`${port.direction}-${idx}`}
                      className={`catalog-port-item ${isExpanded ? 'is-expanded' : ''}`}
                    >
                      <div className="catalog-port-summary-row">
                        <select
                          className="catalog-dir-select"
                          value={port.direction}
                          onChange={(e) =>
                            updatePort(idx, { direction: e.target.value as RouterPortDirection })
                          }
                        >
                          <option value="Input">IN</option>
                          <option value="Output">OUT</option>
                        </select>
                        <input
                          type="number"
                          className="catalog-idx-input mono"
                          value={port.index}
                          onChange={(e) => updatePort(idx, { index: Number(e.target.value) || 0 })}
                          title="Índice de puerto"
                        />
                        <input
                          type="text"
                          className="catalog-label-input"
                          value={port.label}
                          placeholder="Etiqueta"
                          onChange={(e) => updatePort(idx, { label: e.target.value })}
                        />
                        <select
                          className="catalog-media-select"
                          value={port.mediaType}
                          onChange={(e) => {
                            const nextMedia = e.target.value as PortMediaType;
                            const nextAccepted = accepted.includes(nextMedia)
                              ? accepted
                              : [nextMedia, ...accepted];
                            updatePort(idx, {
                              mediaType: nextMedia,
                              acceptedMediaTypes: nextAccepted,
                            });
                          }}
                          title="Tipo de señal principal"
                        >
                          {MEDIA_TYPES.map((m) => (
                            <option key={m} value={m}>
                              {formatPortMediaLabel(m) || m}
                            </option>
                          ))}
                        </select>
                        <span className="catalog-port-badges muted-xs mono" title={acceptedSummary}>
                          {acceptedSummary}
                          {protoSummary ? ` · [${protoSummary}]` : ''}
                        </span>
                        <button
                          type="button"
                          className={`btn btn-xs ${isExpanded ? 'btn-primary' : 'btn-secondary'}`}
                          onClick={() => setExpandedPortIdx(isExpanded ? null : idx)}
                          title="Configurar múltiples señales admitidas y protocolos"
                        >
                          {isExpanded ? 'Ocultar' : 'Señales / Protocolos'}
                        </button>
                        <button
                          type="button"
                          className="btn btn-secondary btn-xs"
                          onClick={() => handleRemovePort(idx)}
                          title="Quitar puerto"
                        >
                          ✕
                        </button>
                      </div>

                      {isExpanded && (
                        <div className="catalog-port-drawer">
                          <div className="catalog-media-chips">
                            <span className="muted-xs" style={{ minWidth: '108px' }}>
                              Señales admitidas:
                            </span>
                            <div style={{ display: 'flex', flexDirection: 'column', gap: '0.35rem', flex: 1 }}>
                              <div className="catalog-chips-wrap">
                                <button
                                  type="button"
                                  className="btn btn-secondary btn-xs"
                                  onClick={() =>
                                    updatePort(idx, {
                                      mediaType: 'Sdi12G',
                                      acceptedMediaTypes: ['Sdi3G', 'Sdi6G', 'Sdi12G'],
                                    })
                                  }
                                >
                                  Preset SDI 3G/6G/12G
                                </button>
                                <button
                                  type="button"
                                  className="btn btn-secondary btn-xs"
                                  onClick={() =>
                                    updatePort(idx, {
                                      mediaType: 'Sdi3G',
                                      acceptedMediaTypes: ['Sdi3G'],
                                    })
                                  }
                                >
                                  Solo 3G-SDI
                                </button>
                              </div>
                              <div className="catalog-chips-wrap">
                                {MEDIA_TYPES.filter((m) => m !== 'Generic').map((m) => {
                                  const active = accepted.includes(m);
                                  return (
                                    <button
                                      key={m}
                                      type="button"
                                      className={`bc-filter-pill ${active ? 'bc-filter-pill-active' : ''}`}
                                      onClick={() => toggleAcceptedMedia(idx, m)}
                                    >
                                      {formatPortMediaLabel(m) || m}
                                    </button>
                                  );
                                })}
                              </div>
                            </div>
                          </div>

                          <label className="catalog-proto-field">
                            <span>
                              Protocolos admitidos en este puerto (puedes añadir varios separados por coma)
                              {isControl ? ' · Control/Red' : ''}
                            </span>
                            <input
                              type="text"
                              placeholder="Ej. Videohub, SW-P-08, PRTP, Ember+, SNMPv2c"
                              value={protoSummary}
                              onChange={(e) => {
                                const list = e.target.value
                                  .split(',')
                                  .map((s) => s.trim())
                                  .filter(Boolean);
                                updatePort(idx, {
                                  allowedProtocols: list.length > 0 ? list : null,
                                  protocolName: list[0] ?? port.protocolName ?? null,
                                });
                              }}
                            />
                          </label>
                          <div className="catalog-chips-wrap">
                            {['Videohub', 'SW-P-08', 'PRTP', 'Ember+', 'TSL UMD v5.0', 'NMOS IS-04', 'SNMPv2c', 'Dante', 'AES67'].map((proto) => {
                              const currentList = port.allowedProtocols ?? (port.protocolName ? [port.protocolName] : []);
                              const active = currentList.some((p) => p.toLowerCase() === proto.toLowerCase());
                              return (
                                <button
                                  key={proto}
                                  type="button"
                                  className={`bc-filter-pill ${active ? 'bc-filter-pill-active' : ''}`}
                                  onClick={() => {
                                    const next = active
                                      ? currentList.filter((p) => p.toLowerCase() !== proto.toLowerCase())
                                      : [...currentList, proto];
                                    updatePort(idx, {
                                      allowedProtocols: next.length > 0 ? next : null,
                                      protocolName: next[0] ?? null,
                                    });
                                  }}
                                >
                                  {proto}
                                </button>
                              );
                            })}
                          </div>

                          <div style={{ display: 'flex', justifyContent: 'flex-end' }}>
                            <button
                              type="button"
                              className="btn btn-secondary btn-xs"
                              onClick={() => applyPortRulesToSiblings(idx)}
                            >
                              Aplicar estas reglas a todos los {port.direction} ({formatPortMediaLabel(port.mediaType) || port.mediaType})
                            </button>
                          </div>
                        </div>
                      )}
                    </div>
                  );
                })}
              </div>
            </div>

            <div className="catalog-editor-footer">
              <div style={{ display: 'flex', gap: '0.5rem' }}>
                <button type="submit" className="btn btn-primary btn-sm" disabled={saving}>
                  {saving ? 'Guardando…' : 'Guardar Plantilla'}
                </button>
                {selectedId && (
                  <button
                    type="button"
                    className="btn btn-secondary btn-sm"
                    disabled={saving}
                    onClick={() => void handleDelete()}
                  >
                    Eliminar
                  </button>
                )}
              </div>
              <span className="muted-xs mono">catalog/{draft.id || '...'}.json</span>
            </div>
          </form>
        </div>
      </div>

      <JsonEditorModal
        open={jsonEditorOpen}
        title={`Default Settings JSON — ${draft.name || draft.id}`}
        initialValue={draft.defaultSettingsJson ?? '{}'}
        onClose={() => setJsonEditorOpen(false)}
        onApply={(next) => setDraft((p) => ({ ...p, defaultSettingsJson: next }))}
      />
    </div>
  );
}
