import { useCallback, useEffect, useState, type FormEvent } from 'react';
import { apiClient } from '../services/apiClient';
import type { DeviceConfiguration, SnmpProfileSummary } from '../types/broadcast';

interface DeviceConfigModalProps {
  open: boolean;
  onClose: () => void;
  onChanged: () => Promise<void>;
}

const DEFAULT_PORTS: Record<string, number> = {
  Videohub: 9990,
  Swp08: 8910,
  TslUmd: 40001,
  Nmos: 80,
  SnmpGeneric: 161,
  SimulatedRouter: 0,
  SimulatedTelemetry: 0,
};

const SETTINGS_PLACEHOLDERS: Record<string, string> = {
  SnmpGeneric: '{"community":"public"}',
  Swp08: '{"matrix":0,"level":0,"inputCount":16,"outputCount":16}',
  TslUmd: '{"version":"5.0","transport":"udp","dleStx":"false"}',
  Nmos: '{"scheme":"http","apiVersion":"v1.3","connectionApiVersion":"v1.1","pollIntervalSeconds":5}',
};

const FALLBACK_DRIVERS = [
  'Videohub',
  'Swp08',
  'TslUmd',
  'Nmos',
  'SnmpGeneric',
  'SimulatedRouter',
  'SimulatedTelemetry',
];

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
  };
}

export function DeviceConfigModal({ open, onClose, onChanged }: DeviceConfigModalProps) {
  const [configs, setConfigs] = useState<DeviceConfiguration[]>([]);
  const [drivers, setDrivers] = useState<string[]>([]);
  const [profiles, setProfiles] = useState<SnmpProfileSummary[]>([]);
  const [editingId, setEditingId] = useState<string | null>(null);
  const [form, setForm] = useState<DeviceConfiguration>(createEmptyForm('Videohub'));
  const [loading, setLoading] = useState(false);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const loadData = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const [fetchedConfigs, fetchedDrivers, fetchedProfiles] = await Promise.all([
        apiClient.getDeviceConfigs(),
        apiClient.getSupportedDrivers(),
        apiClient.getProfiles(),
      ]);
      setConfigs(fetchedConfigs);
      setDrivers(fetchedDrivers);
      setProfiles(fetchedProfiles);
      if (fetchedDrivers.length > 0 && !editingId) {
        setForm((prev) =>
          fetchedDrivers.includes(prev.driverType)
            ? prev
            : createEmptyForm(fetchedDrivers[0]),
        );
      }
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setLoading(false);
    }
  }, [editingId]);

  useEffect(() => {
    if (open) {
      void loadData();
    }
  }, [open, loadData]);

  if (!open) return null;

  const showProfileSelect = form.driverType.toLowerCase().includes('snmp');

  const handleDriverChange = (driverType: string) => {
    setForm((prev) => ({
      ...prev,
      driverType,
      host: prev.host || (driverType.startsWith('Simulated') ? 'simulated' : ''),
      port: DEFAULT_PORTS[driverType] ?? prev.port,
      profilePath: driverType.toLowerCase().includes('snmp')
        ? prev.profilePath || profiles[0]?.fileName || ''
        : '',
    }));
  };

  const handleEdit = (config: DeviceConfiguration) => {
    setEditingId(config.id);
    setError(null);
    setForm({
      ...config,
      profilePath: config.profilePath ?? '',
      settingsJson: config.settingsJson ?? '',
    });
  };

  const handleReset = () => {
    setEditingId(null);
    setError(null);
    setForm(createEmptyForm(drivers[0] ?? 'Videohub'));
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

  return (
    <div className="modal-backdrop" role="dialog" aria-modal="true" aria-label="Manage device configurations">
      <div className="modal-card">
        <div className="panel-header">
          <div>
            <h2>Manage Devices (SQLite Config)</h2>
            <p className="panel-subtitle">Changes persist and hot-reload drivers automatically</p>
          </div>
          <button type="button" className="btn btn-secondary btn-sm" onClick={onClose}>
            Close
          </button>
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
                {configs.map((cfg) => (
                  <li key={cfg.id} className={`config-item ${editingId === cfg.id ? 'selected' : ''}`}>
                    <div>
                      <div className="device-item-top">
                        <strong>{cfg.name}</strong>
                        <span className={`badge ${cfg.enabled ? 'badge-connected' : 'badge-disconnected'}`}>
                          {cfg.enabled ? 'Enabled' : 'Disabled'}
                        </span>
                      </div>
                      <div className="device-meta mono">
                        <span>{cfg.driverType}</span>
                        <span>•</span>
                        <span>{cfg.host}:{cfg.port}</span>
                        {cfg.profilePath && (
                          <>
                            <span>•</span>
                            <span>{cfg.profilePath}</span>
                          </>
                        )}
                      </div>
                    </div>
                    <div className="config-actions">
                      <button type="button" className="btn btn-secondary btn-sm" onClick={() => handleEdit(cfg)}>
                        Edit
                      </button>
                      <button type="button" className="btn btn-secondary btn-sm" onClick={() => void handleDelete(cfg.id)}>
                        Delete
                      </button>
                    </div>
                  </li>
                ))}
              </ul>
            )}
          </div>

          <form className="modal-section device-form" onSubmit={handleSubmit}>
            <h3>{editingId ? `Edit: ${editingId}` : 'New Device Configuration'}</h3>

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
                {(drivers.length > 0 ? drivers : FALLBACK_DRIVERS).map((driver) => (
                  <option key={driver} value={driver}>
                    {driver}
                  </option>
                ))}
              </select>
            </label>

            <div className="form-row">
              <label>
                Host
                <input
                  required
                  value={form.host}
                  onChange={(e) => setForm({ ...form, host: e.target.value })}
                  placeholder="192.168.10.150"
                />
              </label>
              <label>
                Port
                <input
                  required
                  type="number"
                  min={0}
                  max={65535}
                  value={form.port}
                  onChange={(e) => setForm({ ...form, port: Number(e.target.value) })}
                />
              </label>
            </div>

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
    </div>
  );
}
