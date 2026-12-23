import { useCallback, useEffect, useMemo, useState, type FormEvent } from 'react';
import { apiClient } from '../services/apiClient';
import type {
  DeviceBlueprint,
  DeviceConfiguration,
  DeviceOperationMode,
  DeviceRole,
  SnmpProfileSummary,
} from '../types/broadcast';
import { formatPortMediaLabel } from '../utils/portMedia';
import { PlantModeModal, type PlantModeSummary } from './PlantModeModal';

interface DeviceConfigModalProps {
  open: boolean;
  onClose: () => void;
  onChanged: () => Promise<void>;
  onOpenSimulatorBench?: (deviceId: string) => void;
}

const DEFAULT_PORTS: Record<string, number> = {
  Videohub: 9990,
  HyperDeck: 9993,
  EmberPlus: 9000,
  Swp08: 8910,
  TslUmd: 40001,
  Nmos: 80,
  SnmpGeneric: 161,
  SimulatedRouter: 0,
  SimulatedTelemetry: 0,
  SimulatedSwitcher: 0,
  SimulatedSignalSource: 0,
};

const SETTINGS_PLACEHOLDERS: Record<string, string> = {
  SnmpGeneric: '{"community":"public"}',
  Swp08: '{"matrix":0,"level":0,"inputCount":16,"outputCount":16}',
  TslUmd: '{"version":"5.0","transport":"udp","dleStx":"false"}',
  Nmos: '{"scheme":"http","apiVersion":"v1.3","connectionApiVersion":"v1.1","pollIntervalSeconds":5}',
  SimulatedRouter: '{"inputCount":16,"outputCount":16}',
  SimulatedSwitcher: '{"linkedTallyDeviceId":"tsl-mv-v5","tallyScreen":"0"}',
  SimulatedSignalSource: '{"signalName":"CAM 1","videoFormat":"1080p50","mediaLabel":"3G-SDI"}',
};

const FALLBACK_DRIVERS = [
  'Videohub',
  'HyperDeck',
  'EmberPlus',
  'Swp08',
  'TslUmd',
  'Nmos',
  'SnmpGeneric',
  'SimulatedRouter',
  'SimulatedTelemetry',
  'SimulatedSwitcher',
  'SimulatedSignalSource',
];

function parseSignalSourceSettings(settingsJson?: string | null): {
  signalName: string;
  videoFormat: string;
  mediaLabel: string;
  portCount: string;
  extra: Record<string, unknown>;
} {
  let obj: Record<string, unknown> = {};
  if (settingsJson && settingsJson.trim().length > 0) {
    try {
      const parsed = JSON.parse(settingsJson);
      if (parsed && typeof parsed === 'object' && !Array.isArray(parsed)) {
        obj = parsed as Record<string, unknown>;
      }
    } catch {
      obj = {};
    }
  }
  return {
    signalName: typeof obj.signalName === 'string' ? obj.signalName : '',
    videoFormat: typeof obj.videoFormat === 'string' ? obj.videoFormat : '1080p50',
    mediaLabel: typeof obj.mediaLabel === 'string' ? obj.mediaLabel : '3G-SDI',
    portCount: typeof obj.portCount === 'string' || typeof obj.portCount === 'number'
      ? String(obj.portCount)
      : '1',
    extra: obj,
  };
}

function updateSignalSourceSettings(
  settingsJson: string | null | undefined,
  patch: { signalName?: string; videoFormat?: string },
): string {
  const cur = parseSignalSourceSettings(settingsJson);
  const next: Record<string, unknown> = {
    ...cur.extra,
    signalName: patch.signalName ?? cur.signalName,
    videoFormat: patch.videoFormat ?? cur.videoFormat,
    mediaLabel: cur.mediaLabel || '3G-SDI',
    portCount: cur.portCount || '1',
  };
  return JSON.stringify(next);
}

const PROTOCOL_SIMULATION_DRIVERS = new Set([
  'Videohub',
  'Swp08',
  'TslUmd',
  'HyperDeck',
  'Nmos',
  'EmberPlus',
  'SnmpGeneric',
]);

const DIAGRAM_UTILITY_DRIVERS = new Set([
  'SimulatedSwitcher',
  'SimulatedSignalSource',
]);

const LEGACY_FAKE_DRIVERS = new Set([
  'SimulatedRouter',
  'SimulatedVideohub',
  'SimulatedTelemetry',
]);

function supportsProtocolSimulation(driverType: string): boolean {
  return PROTOCOL_SIMULATION_DRIVERS.has(driverType);
}

function isLegacyFakeDriver(driverType: string): boolean {
  return LEGACY_FAKE_DRIVERS.has(driverType);
}

function computePlantModeSummary(configs: DeviceConfiguration[]): PlantModeSummary {
  const compatible = configs.filter((c) => supportsProtocolSimulation(c.driverType));
  if (compatible.length === 0) return 'None';
  const simCount = compatible.filter((c) => c.mode === 'Simulated').length;
  if (simCount === 0) return 'All Real';
  if (simCount === compatible.length) return 'All Simulated';
  return 'Hybrid';
}

function createEmptyForm(defaultDriver: string): DeviceConfiguration {
  return {
    id: '',
    name: '',
    driverType: defaultDriver,
    host: defaultDriver.startsWith('Simulated') ? 'simulated' : '',
    port: DEFAULT_PORTS[defaultDriver] ?? 0,
    enabled: true,
    profilePath: '',
    settingsJson: '',
    blueprintId: '',
    mode: 'Real',
    simulatedHost: '',
    simulatedPort: DEFAULT_PORTS[defaultDriver] ?? 0,
    simulatorSettingsJson: '',
  };
}

function summarizeBlueprintPorts(bp: DeviceBlueprint): string {
  const ports = bp.ports ?? [];
  const inCount = ports.filter((p) => p.direction === 'Input').length;
  const outCount = ports.filter((p) => p.direction === 'Output').length;
  const mediaSet = Array.from(
    new Set(ports.map((p) => formatPortMediaLabel(p.mediaType)).filter(Boolean)),
  );
  return `${inCount} IN / ${outCount} OUT${mediaSet.length > 0 ? ` · ${mediaSet.join(', ')}` : ''}`;
}

export function DeviceConfigModal({ open, onClose, onChanged, onOpenSimulatorBench }: DeviceConfigModalProps) {
  const [configs, setConfigs] = useState<DeviceConfiguration[]>([]);
  const [drivers, setDrivers] = useState<string[]>([]);
  const [profiles, setProfiles] = useState<SnmpProfileSummary[]>([]);
  const [catalog, setCatalog] = useState<DeviceBlueprint[]>([]);
  const [editingId, setEditingId] = useState<string | null>(null);
  const [form, setForm] = useState<DeviceConfiguration>(createEmptyForm('Videohub'));
  const [loading, setLoading] = useState(false);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [plantModeOpen, setPlantModeOpen] = useState(false);

  const loadData = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const [fetchedConfigs, fetchedDrivers, fetchedProfiles, fetchedCatalog] = await Promise.all([
        apiClient.getDeviceConfigs(),
        apiClient.getSupportedDrivers(),
        apiClient.getProfiles(),
        apiClient.getCatalog().catch(() => [] as DeviceBlueprint[]),
      ]);
      setConfigs(fetchedConfigs);
      setDrivers(fetchedDrivers);
      setProfiles(fetchedProfiles);
      setCatalog(fetchedCatalog);
      const selectableDrivers = fetchedDrivers.filter((d) => !isLegacyFakeDriver(d));
      if (selectableDrivers.length > 0 && !editingId) {
        setForm((prev) =>
          selectableDrivers.includes(prev.driverType)
            ? prev
            : createEmptyForm(selectableDrivers[0]),
        );
      }
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setLoading(false);
    }
  }, [editingId]);

  const catalogByRole = useMemo(() => {
    const groups = new Map<DeviceRole, DeviceBlueprint[]>();
    for (const bp of catalog) {
      const list = groups.get(bp.role) ?? [];
      list.push(bp);
      groups.set(bp.role, list);
    }
    return Array.from(groups.entries());
  }, [catalog]);

  const selectedBlueprint = useMemo(
    () => (form.blueprintId ? catalog.find((bp) => bp.id === form.blueprintId) ?? null : null),
    [catalog, form.blueprintId],
  );

  const plantModeSummary = useMemo(() => computePlantModeSummary(configs), [configs]);

  useEffect(() => {
    if (open) {
      void loadData();
    }
  }, [open, loadData]);

  if (!open) return null;

  const showProfileSelect = form.driverType.toLowerCase().includes('snmp');
  const canSimulateProtocol = supportsProtocolSimulation(form.driverType);
  const currentMode: DeviceOperationMode = canSimulateProtocol ? (form.mode ?? 'Real') : 'Real';
  const editingLegacyDriver = editingId !== null && isLegacyFakeDriver(form.driverType);
  const allDriverOptions = drivers.length > 0 ? drivers : FALLBACK_DRIVERS;
  const protocolDriverOptions = allDriverOptions.filter(
    (d) => !DIAGRAM_UTILITY_DRIVERS.has(d) && !isLegacyFakeDriver(d),
  );
  const diagramUtilityOptions = allDriverOptions.filter((d) => DIAGRAM_UTILITY_DRIVERS.has(d));

  const handleDriverChange = (driverType: string) => {
    const nextPort = DEFAULT_PORTS[driverType] ?? form.port;
    setForm((prev) => ({
      ...prev,
      driverType,
      host: prev.host || (driverType.startsWith('Simulated') ? 'simulated' : ''),
      port: nextPort,
      mode: supportsProtocolSimulation(driverType) ? (prev.mode ?? 'Real') : 'Real',
      simulatedPort: prev.simulatedPort || nextPort,
      profilePath: driverType.toLowerCase().includes('snmp')
        ? prev.profilePath || profiles[0]?.fileName || ''
        : '',
      settingsJson:
        driverType === 'SimulatedSignalSource' && !(prev.settingsJson ?? '').trim()
          ? updateSignalSourceSettings(null, { signalName: prev.name.trim() || 'CAM 1' })
          : prev.settingsJson,
    }));
  };

  const handleBlueprintChange = (blueprintId: string) => {
    if (!blueprintId) {
      setForm((prev) => ({ ...prev, blueprintId: '' }));
      return;
    }

    const bp = catalog.find((item) => item.id === blueprintId);
    if (!bp) return;

    setForm((prev) => ({
      ...prev,
      blueprintId: bp.id,
      name: prev.name.trim().length > 0 ? prev.name : bp.name,
      driverType: bp.driverType,
      host:
        bp.controlTransport === 'Virtual' || bp.driverType.startsWith('Simulated')
          ? 'simulated'
          : prev.host === 'simulated'
            ? ''
            : prev.host,
      port: bp.defaultPort,
      simulatedPort: bp.simulatorDefaults?.supportsSimulation
        ? bp.simulatorDefaults.defaultSimulatedPort
        : prev.simulatedPort || bp.defaultPort,
      simulatorSettingsJson: bp.simulatorDefaults?.defaultSimulatorSettingsJson ?? prev.simulatorSettingsJson,
      profilePath: bp.snmpProfilePath ?? (bp.driverType.toLowerCase().includes('snmp') ? prev.profilePath : ''),
      settingsJson: bp.defaultSettingsJson ?? prev.settingsJson,
    }));
  };

  const handleEdit = (config: DeviceConfiguration) => {
    setEditingId(config.id);
    setError(null);
    setForm({
      ...config,
      profilePath: config.profilePath ?? '',
      settingsJson: config.settingsJson ?? '',
      blueprintId: config.blueprintId ?? '',
      mode: config.mode ?? 'Real',
      simulatedHost: config.simulatedHost ?? '',
      simulatedPort: config.simulatedPort ?? DEFAULT_PORTS[config.driverType] ?? 0,
      simulatorSettingsJson: config.simulatorSettingsJson ?? '',
    });
  };

  const handleReset = () => {
    setEditingId(null);
    setError(null);
    const preferred =
      drivers.find((d) => !isLegacyFakeDriver(d)) ?? 'Videohub';
    setForm(createEmptyForm(preferred));
  };

  const handleSubmit = async (e: FormEvent) => {
    e.preventDefault();
    setSaving(true);
    setError(null);

    const payload: DeviceConfiguration = {
      id: form.id.trim(),
      name: form.name.trim(),
      driverType: form.driverType,
      host: form.host.trim(),
      port: Number(form.port),
      enabled: form.enabled,
      profilePath: showProfileSelect ? (form.profilePath?.trim() || null) : null,
      settingsJson: form.settingsJson?.trim() || null,
      blueprintId: form.blueprintId?.trim() || null,
      mode: canSimulateProtocol ? currentMode : 'Real',
      simulatedHost: canSimulateProtocol ? (form.simulatedHost?.trim() || null) : null,
      simulatedPort: canSimulateProtocol && form.simulatedPort ? Number(form.simulatedPort) : null,
      simulatorSettingsJson: canSimulateProtocol ? (form.simulatorSettingsJson?.trim() || null) : null,
    };

    try {
      if (editingId) {
        await apiClient.updateDeviceConfig(editingId, payload);
      } else {
        await apiClient.createDeviceConfig(payload);
      }
      await loadData();
      await onChanged();
      handleReset();
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setSaving(false);
    }
  };

  const handleDelete = async (id: string) => {
    setError(null);
    try {
      await apiClient.deleteDeviceConfig(id);
      if (editingId === id) {
        handleReset();
      }
      await loadData();
      await onChanged();
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    }
  };

  const handleQuickSwitchMode = async (cfg: DeviceConfiguration) => {
    const nextMode: DeviceOperationMode = cfg.mode === 'Simulated' ? 'Real' : 'Simulated';
    setError(null);
    try {
      await apiClient.switchDeviceMode(cfg.id, nextMode);
      await loadData();
      await onChanged();
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    }
  };

  return (
    <div className="modal-backdrop" role="dialog" aria-modal="true" aria-label="Manage device configurations">
      <div className="modal-card">
        <div className="panel-header">
          <div>
            <h2>Manage Devices (SQLite Config)</h2>
            <p className="panel-subtitle">Changes persist and hot-reload drivers automatically</p>
          </div>
          <div className="config-actions">
            {plantModeSummary !== 'None' && (
              <button
                type="button"
                className="btn btn-secondary btn-sm"
                onClick={() => setPlantModeOpen(true)}
              >
                Plant Mode: {plantModeSummary}
              </button>
            )}
            <button type="button" className="btn btn-secondary btn-sm" onClick={onClose}>
              Close
            </button>
          </div>
        </div>

        {error && <p className="inline-error">{error}</p>}

        <div className="modal-grid">
          <div className="modal-section">
            <h3>Saved Configurations ({configs.length})</h3>
            {loading ? (
              <p className="empty-state">Loading configurations…</p>
            ) : configs.length === 0 ? (
              <p className="empty-state">No persistent device configurations yet.</p>
            ) : (
              <ul className="config-list">
                {configs.map((cfg) => {
                  const rowCanSim = supportsProtocolSimulation(cfg.driverType);
                  const isSimMode = cfg.mode === 'Simulated';
                  return (
                  <li key={cfg.id} className={`config-item ${editingId === cfg.id ? 'selected' : ''}`}>
                    <div>
                      <div className="device-item-top">
                        <strong>{cfg.name}</strong>
                        <span className={`badge ${cfg.enabled ? 'badge-connected' : 'badge-disconnected'}`}>
                          {cfg.enabled ? 'Enabled' : 'Disabled'}
                        </span>
                        {rowCanSim && (
                          <span className={`badge ${isSimMode ? 'badge-info' : 'badge-secondary'}`}>
                            {isSimMode
                              ? `Sim: ${cfg.simulatedHost || 'auto'}:${cfg.simulatedPort || DEFAULT_PORTS[cfg.driverType] || 0}`
                              : 'Real'}
                          </span>
                        )}
                      </div>
                      <div className="device-meta mono">
                        <span>{cfg.driverType}</span>
                        <span>•</span>
                        <span>{cfg.host || '—'}:{cfg.port}</span>
                        {cfg.driverType === 'SimulatedSignalSource' && (() => {
                          const s = parseSignalSourceSettings(cfg.settingsJson);
                          return s.signalName ? (
                            <>
                              <span>•</span>
                              <span>Signal: {s.signalName}</span>
                            </>
                          ) : null;
                        })()}
                        {cfg.profilePath && (
                          <>
                            <span>•</span>
                            <span>{cfg.profilePath}</span>
                          </>
                        )}
                      </div>
                    </div>
                    <div className="config-actions">
                      {rowCanSim && isSimMode && onOpenSimulatorBench && (
                        <button
                          type="button"
                          className="btn btn-secondary btn-sm"
                          onClick={() => onOpenSimulatorBench(cfg.id)}
                        >
                          Bench
                        </button>
                      )}
                      {rowCanSim && (
                        <button
                          type="button"
                          className="btn btn-secondary btn-sm"
                          onClick={() => void handleQuickSwitchMode(cfg)}
                        >
                          {isSimMode ? 'Switch to Real' : 'Switch to Sim'}
                        </button>
                      )}
                      <button type="button" className="btn btn-secondary btn-sm" onClick={() => handleEdit(cfg)}>
                        Edit
                      </button>
                      <button type="button" className="btn btn-secondary btn-sm" onClick={() => void handleDelete(cfg.id)}>
                        Delete
                      </button>
                    </div>
                  </li>
                  );
                })}
              </ul>
            )}
          </div>

          <form className="modal-section device-form" onSubmit={handleSubmit}>
            <h3>{editingId ? `Edit: ${editingId}` : 'New Device Configuration'}</h3>

            {catalog.length > 0 && (
              <label>
                Device Catalog Template (optional)
                <select
                  value={form.blueprintId ?? ''}
                  onChange={(e) => handleBlueprintChange(e.target.value)}
                >
                  <option value="">— Custom / Manual —</option>
                  {catalogByRole.map(([role, items]) => (
                    <optgroup key={role} label={role}>
                      {items.map((bp) => (
                        <option key={bp.id} value={bp.id}>
                          {bp.name} ({bp.controlTransport}:{bp.defaultPort})
                        </option>
                      ))}
                    </optgroup>
                  ))}
                </select>
              </label>
            )}

            {selectedBlueprint && (
              <div className="blueprint-card">
                <div className="blueprint-card-header">
                  <strong>{selectedBlueprint.controlProtocol}</strong>
                  <span className="badge badge-info">{selectedBlueprint.role}</span>
                </div>
                <p className="blueprint-card-desc">{selectedBlueprint.description}</p>
                <div className="blueprint-card-meta mono">
                  {summarizeBlueprintPorts(selectedBlueprint)}
                </div>
                {selectedBlueprint.simulatorDefaults?.supportsSimulation && (
                  <p className="blueprint-card-guide">
                    <strong>Digital Twin ready:</strong> Select <em>Simulated</em> mode to launch a protocol-faithful sidecar on port {selectedBlueprint.simulatorDefaults.defaultSimulatedPort}.
                  </p>
                )}
                {selectedBlueprint.configurationGuide && (
                  <p className="blueprint-card-guide">
                    <strong>Config:</strong> {selectedBlueprint.configurationGuide}
                  </p>
                )}
                {selectedBlueprint.operations && selectedBlueprint.operations.length > 0 && (
                  <ul className="blueprint-ops-list">
                    {selectedBlueprint.operations.map((op) => (
                      <li key={op.name}>
                        <strong>{op.name}:</strong> {op.description}
                      </li>
                    ))}
                  </ul>
                )}
              </div>
            )}

            <label>
              ID
              <input
                required
                disabled={editingId !== null}
                value={form.id}
                onChange={(e) => setForm({ ...form, id: e.target.value })}
                placeholder="vh-mcr-1"
              />
            </label>

            <label>
              Name
              <input
                required
                value={form.name}
                onChange={(e) => setForm({ ...form, name: e.target.value })}
                placeholder="MCR Videohub 20x20"
              />
            </label>

            <label>
              Driver Type
              <select
                value={form.driverType}
                onChange={(e) => handleDriverChange(e.target.value)}
              >
                {protocolDriverOptions.length > 0 && (
                  <optgroup label="Protocol Drivers">
                    {protocolDriverOptions.map((driver) => (
                      <option key={driver} value={driver}>
                        {driver}
                      </option>
                    ))}
                  </optgroup>
                )}
                {diagramUtilityOptions.length > 0 && (
                  <optgroup label="Diagram Utilities">
                    {diagramUtilityOptions.map((driver) => (
                      <option key={driver} value={driver}>
                        {driver}
                      </option>
                    ))}
                  </optgroup>
                )}
                {editingLegacyDriver && (
                  <optgroup label="Legacy (Deprecated)">
                    <option value={form.driverType}>
                      {form.driverType} (Legacy)
                    </option>
                  </optgroup>
                )}
              </select>
            </label>

            {editingLegacyDriver && (
              <p className="legacy-warning">
                Legacy in-process fake driver (deprecated). Prefer creating a Protocol Driver in Simulated mode.
              </p>
            )}

            {canSimulateProtocol && (
              <label>
                Operation Mode
                <select
                  aria-label="Operation Mode"
                  value={currentMode}
                  onChange={(e) =>
                    setForm({ ...form, mode: e.target.value as DeviceOperationMode })
                  }
                >
                  <option value="Real">Real Hardware</option>
                  <option value="Simulated">Simulated (Protocol Sidecar)</option>
                </select>
              </label>
            )}

            <div className="form-row">
              <label>
                {canSimulateProtocol ? 'Real Host' : 'Host'}
                <input
                  required={currentMode === 'Real'}
                  aria-label={canSimulateProtocol ? 'Real Host' : 'Host'}
                  value={form.host}
                  onChange={(e) => setForm({ ...form, host: e.target.value })}
                  placeholder="192.168.10.150"
                />
              </label>
              <label>
                {canSimulateProtocol ? 'Real Port' : 'Port'}
                <input
                  required
                  type="number"
                  min={0}
                  max={65535}
                  aria-label={canSimulateProtocol ? 'Real Port' : 'Port'}
                  value={form.port}
                  onChange={(e) => setForm({ ...form, port: Number(e.target.value) })}
                />
              </label>
            </div>

            {canSimulateProtocol && currentMode === 'Simulated' && (
              <div className="form-row">
                <label>
                  Simulated Bind IP
                  <input
                    aria-label="Simulated Bind IP"
                    value={form.simulatedHost ?? ''}
                    onChange={(e) => setForm({ ...form, simulatedHost: e.target.value })}
                    placeholder="auto (127.0.10.x)"
                  />
                </label>
                <label>
                  Simulated Port
                  <input
                    type="number"
                    min={0}
                    max={65535}
                    aria-label="Simulated Port"
                    value={form.simulatedPort ?? DEFAULT_PORTS[form.driverType] ?? 0}
                    onChange={(e) => setForm({ ...form, simulatedPort: Number(e.target.value) })}
                  />
                </label>
              </div>
            )}

            {showProfileSelect && (
              <label>
                SNMP Profile
                <select
                  required
                  value={form.profilePath ?? ''}
                  onChange={(e) => setForm({ ...form, profilePath: e.target.value })}
                >
                  <option value="">Select profile…</option>
                  {profiles.map((profile) => (
                    <option key={profile.fileName} value={profile.fileName}>
                      {profile.name} ({profile.fileName})
                    </option>
                  ))}
                </select>
              </label>
            )}

            {form.driverType === 'SimulatedSignalSource' && (() => {
              const sigSettings = parseSignalSourceSettings(form.settingsJson);
              return (
                <div className="form-row">
                  <label>
                    Output Signal Name
                    <input
                      value={sigSettings.signalName}
                      onChange={(e) =>
                        setForm({
                          ...form,
                          settingsJson: updateSignalSourceSettings(form.settingsJson, {
                            signalName: e.target.value,
                          }),
                        })
                      }
                      placeholder="CAM 1"
                    />
                  </label>
                  <label>
                    Video Format
                    <select
                      value={sigSettings.videoFormat}
                      onChange={(e) =>
                        setForm({
                          ...form,
                          settingsJson: updateSignalSourceSettings(form.settingsJson, {
                            videoFormat: e.target.value,
                          }),
                        })
                      }
                    >
                      <option value="1080p50">1080p50</option>
                      <option value="1080i50">1080i50</option>
                      <option value="2160p50">2160p50</option>
                      <option value="720p50">720p50</option>
                    </select>
                  </label>
                </div>
              );
            })()}

            <label>
              Settings JSON (optional)
              <input
                value={form.settingsJson ?? ''}
                onChange={(e) => setForm({ ...form, settingsJson: e.target.value })}
                placeholder={SETTINGS_PLACEHOLDERS[form.driverType] ?? '{"key":"value"}'}
              />
            </label>

            <label className="checkbox-inline">
              <input
                type="checkbox"
                checked={form.enabled}
                onChange={(e) => setForm({ ...form, enabled: e.target.checked })}
              />
              Enabled (auto-start on boot)
            </label>

            <div className="config-actions">
              <button type="submit" className="btn btn-primary" disabled={saving}>
                {saving ? 'Saving…' : editingId ? 'Update Device' : 'Create Device'}
              </button>
              {editingId && (
                <button type="button" className="btn btn-secondary" onClick={handleReset}>
                  Cancel Edit
                </button>
              )}
            </div>
          </form>
        </div>
      </div>

      <PlantModeModal
        open={plantModeOpen}
        currentPlantMode={plantModeSummary}
        onClose={() => setPlantModeOpen(false)}
        onApplied={async () => {
          await loadData();
          await onChanged();
        }}
      />
    </div>
  );
}
