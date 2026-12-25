import type { DeviceSummary, Parameter } from '../../types/broadcast';

interface ParametersPanelProps {
  device: DeviceSummary | null;
  parameters: Parameter[];
  polling: boolean;
  error: string | null;
  onPollNow: () => void;
}

function formatValue(value: unknown): string {
  if (value === null || value === undefined) return '—';
  if (typeof value === 'object') return JSON.stringify(value);
  return String(value);
}

export function ParametersPanel({
  device,
  parameters,
  polling,
  error,
  onPollNow,
}: ParametersPanelProps) {
  const canPoll = device?.capabilities.includes('TelemetryProvider') ?? false;

  return (
    <section className="panel">
      <div className="panel-header">
        <div>
          <h2>Telemetry Parameters</h2>
          {device && <p className="panel-subtitle">{device.name} ({device.id})</p>}
        </div>
        {device && (
          <button
            type="button"
            className="btn btn-secondary btn-sm"
            onClick={onPollNow}
            disabled={!canPoll || polling}
            title={canPoll ? 'Poll device telemetry now' : 'Device does not expose TelemetryProvider'}
          >
            {polling ? 'Polling…' : 'Poll Now'}
          </button>
        )}
      </div>

      {error && <p className="inline-error">{error}</p>}

      {!device ? (
        <p className="empty-state">Select a device to inspect telemetry parameters.</p>
      ) : parameters.length === 0 ? (
        <p className="empty-state">
          No telemetry parameters received yet for <strong>{device.name}</strong>.
        </p>
      ) : (
        <div className="table-wrap">
          <table>
            <thead>
              <tr>
                <th>Parameter</th>
                <th>ID</th>
                <th>Value</th>
                <th>Quality</th>
                <th>Updated</th>
              </tr>
            </thead>
            <tbody>
              {parameters.map((param) => (
                <tr key={param.id}>
                  <td>{param.name}</td>
                  <td className="mono">{param.id}</td>
                  <td className="mono value-cell">
                    {formatValue(param.value)}
                    {param.unit ? <span className="unit"> {param.unit}</span> : null}
                  </td>
                  <td>
                    <span className={`badge ${param.isValid ? 'badge-connected' : 'badge-warning'}`}>
                      {param.isValid ? 'Valid' : 'Invalid'}
                    </span>
                  </td>
                  <td className="mono muted">
                    {new Date(param.timestamp).toLocaleTimeString()}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  );
}
