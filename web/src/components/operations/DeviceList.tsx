import { useState, type FormEvent } from 'react';
import type {
  ConnectionState,
  DeviceSummary,
  UpsertDeviceRequest,
} from '../../types/broadcast';

interface DeviceListProps {
  devices: DeviceSummary[];
  selectedDeviceId: string | null;
  onSelect: (deviceId: string) => void;
  onCreate: (request: UpsertDeviceRequest) => Promise<void>;
  onDelete: (deviceId: string) => Promise<void>;
  onOpenManage: () => void;
}

const STATE_CLASS: Record<ConnectionState, string> = {
  Connected: 'badge-connected',
  Connecting: 'badge-pending',
  Reconnecting: 'badge-pending',
  Disconnected: 'badge-disconnected',
  Faulted: 'badge-critical',
};

const EMPTY_FORM: UpsertDeviceRequest = {
  id: '',
  name: '',
  deviceType: 'VideoRouter',
  protocol: 'Videohub',
  endpoint: '',
  profileName: '',
};

export function DeviceList({
  devices,
  selectedDeviceId,
  onSelect,
  onCreate,
  onDelete,
  onOpenManage,
}: DeviceListProps) {
  const [showForm, setShowForm] = useState(false);
  const [form, setForm] = useState<UpsertDeviceRequest>(EMPTY_FORM);
  const [submitting, setSubmitting] = useState(false);
  const [formError, setFormError] = useState<string | null>(null);

  const handleSubmit = async (e: FormEvent) => {
    e.preventDefault();
    setFormError(null);
    setSubmitting(true);
    try {
      await onCreate({
        id: form.id.trim(),
        name: form.name.trim(),
        deviceType: form.deviceType.trim(),
        protocol: form.protocol.trim(),
        endpoint: form.endpoint.trim(),
        profileName: form.profileName?.trim() || null,
      });
      setForm(EMPTY_FORM);
      setShowForm(false);
    } catch (err) {
      setFormError(err instanceof Error ? err.message : String(err));
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <aside className="panel device-sidebar">
      <div className="panel-header">
        <h2>Devices ({devices.length})</h2>
        <div className="config-actions">
          <button
            type="button"
            className="btn btn-secondary btn-sm"
            onClick={onOpenManage}
          >
            Manage
          </button>
          <button
            type="button"
            className="btn btn-primary btn-sm"
            onClick={() => setShowForm((v) => !v)}
          >
            {showForm ? 'Cancel' : '+ Quick'}
          </button>
        </div>
      </div>

      {showForm && (
        <form className="device-form" onSubmit={handleSubmit}>
          <label>
            ID
            <input
              required
              value={form.id}
              onChange={(e) => setForm({ ...form, id: e.target.value })}
              placeholder="vh-main-1"
            />
          </label>
          <label>
            Name
            <input
              required
              value={form.name}
              onChange={(e) => setForm({ ...form, name: e.target.value })}
              placeholder="Studio Videohub"
            />
          </label>
          <div className="form-row">
            <label>
              Type
              <select
                value={form.deviceType}
                onChange={(e) => setForm({ ...form, deviceType: e.target.value })}
              >
                <option value="VideoRouter">VideoRouter</option>
                <option value="Multiviewer">Multiviewer</option>
                <option value="Server">Server</option>
                <option value="GenericSnmp">GenericSnmp</option>
              </select>
            </label>
            <label>
              Protocol
              <select
                value={form.protocol}
                onChange={(e) => setForm({ ...form, protocol: e.target.value })}
              >
                <option value="Videohub">Videohub</option>
                <option value="SNMP">SNMP</option>
                <option value="TCP">TCP</option>
                <option value="UDP">UDP</option>
                <option value="Serial">Serial</option>
              </select>
            </label>
          </div>
          <label>
            Endpoint
            <input
              required
              value={form.endpoint}
              onChange={(e) => setForm({ ...form, endpoint: e.target.value })}
              placeholder="192.168.1.10:9990"
            />
          </label>
          <label>
            SNMP Profile (optional)
            <input
              value={form.profileName ?? ''}
              onChange={(e) => setForm({ ...form, profileName: e.target.value })}
              placeholder="generic-mib2"
            />
          </label>
          {formError && <p className="inline-error">{formError}</p>}
          <button type="submit" className="btn btn-primary" disabled={submitting}>
            {submitting ? 'Saving…' : 'Save Device'}
          </button>
        </form>
      )}

      {devices.length === 0 ? (
        <p className="empty-state">
          No devices registered yet. Add a device to start monitoring.
        </p>
      ) : (
        <ul className="device-list">
          {devices.map((device) => {
            const isSelected = device.id === selectedDeviceId;
            return (
              <li
                key={device.id}
                className={`device-item ${isSelected ? 'selected' : ''}`}
              >
                <button
                  type="button"
                  className="device-select"
                  onClick={() => onSelect(device.id)}
                >
                  <div className="device-item-top">
                    <span className="device-name">{device.name}</span>
                    <span className={`badge ${STATE_CLASS[device.connectionState]}`}>
                      {device.connectionState}
                    </span>
                  </div>
                  <div className="device-meta">
                    <span>{device.protocol}</span>
                    <span>•</span>
                    <span className="mono">{device.endpoint}</span>
                  </div>
                  <div className="capability-tags">
                    {device.capabilities.length > 0 ? (
                      device.capabilities.map((cap) => (
                        <span key={cap} className="tag">
                          {cap}
                        </span>
                      ))
                    ) : (
                      <span className="tag tag-muted">No active driver</span>
                    )}
                  </div>
                </button>
                <button
                  type="button"
                  className="btn-icon"
                  title={`Delete ${device.name}`}
                  aria-label={`Delete ${device.name}`}
                  onClick={() => void onDelete(device.id)}
                >
                  ×
                </button>
              </li>
            );
          })}
        </ul>
      )}
    </aside>
  );
}
