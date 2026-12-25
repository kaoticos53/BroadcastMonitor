import { useCallback, useEffect, useMemo, useState } from 'react';
import {
  CartesianGrid,
  Line,
  LineChart,
  ResponsiveContainer,
  Tooltip,
  XAxis,
  YAxis,
} from 'recharts';
import { apiClient } from '../../services/apiClient';
import type {
  AlarmHistoryEntry,
  AlarmSeverity,
  AlarmState,
  DeviceSummary,
  Parameter,
  ParameterChangedEvent,
  TelemetrySample,
  TimeRangeKey,
} from '../../types/broadcast';

interface DeviceDetailPanelProps {
  device: DeviceSummary | null;
  parameters: Parameter[];
  latestParameterEvent: ParameterChangedEvent | null;
  alarmEventSeq: number;
}

type DetailTab = 'charts' | 'alarmHistory';

const RANGE_MS: Record<TimeRangeKey, number> = {
  '15m': 15 * 60 * 1000,
  '1h': 60 * 60 * 1000,
  '24h': 24 * 60 * 60 * 1000,
};

const RANGE_LABELS: TimeRangeKey[] = ['15m', '1h', '24h'];

const LINE_COLORS = ['#2f81f7', '#2ea043', '#d29922', '#a371f7', '#39c5cf', '#f85149'];

const SEVERITY_CLASS: Record<AlarmSeverity, string> = {
  Critical: 'badge-critical',
  Warning: 'badge-warning',
  Ok: 'badge-connected',
  Unknown: 'badge-disconnected',
};

const STATE_CLASS: Record<AlarmState, string> = {
  Active: 'badge-critical',
  Acked: 'badge-warning',
  Cleared: 'badge-disconnected',
};

interface ChartPoint {
  timeMs: number;
  value: number;
}

function toFiniteNumber(value: unknown): number | null {
  if (typeof value === 'number' && Number.isFinite(value)) {
    return value;
  }
  if (typeof value === 'string' && value.trim() !== '') {
    const parsed = Number(value);
    if (Number.isFinite(parsed)) {
      return parsed;
    }
  }
  return null;
}

function formatTickTime(timeMs: number, range: TimeRangeKey): string {
  const date = new Date(timeMs);
  if (range === '24h') {
    return date.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' });
  }
  return date.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit', second: '2-digit' });
}

function formatTimestamp(iso?: string | null): string {
  if (!iso) return '—';
  return new Date(iso).toLocaleString();
}

export function DeviceDetailPanel({
  device,
  parameters,
  latestParameterEvent,
  alarmEventSeq,
}: DeviceDetailPanelProps) {
  const [activeTab, setActiveTab] = useState<DetailTab>('charts');
  const [range, setRange] = useState<TimeRangeKey>('15m');
  const [samples, setSamples] = useState<TelemetrySample[]>([]);
  const [historyLoading, setHistoryLoading] = useState(false);
  const [historyError, setHistoryError] = useState<string | null>(null);

  const [alarmHistory, setAlarmHistory] = useState<AlarmHistoryEntry[]>([]);
  const [alarmHistoryLoading, setAlarmHistoryLoading] = useState(false);
  const [alarmHistoryError, setAlarmHistoryError] = useState<string | null>(null);

  const deviceId = device?.id ?? null;

  const loadTelemetryHistory = useCallback(async () => {
    if (!deviceId) {
      setSamples([]);
      return;
    }

    setHistoryLoading(true);
    setHistoryError(null);
    try {
      const now = Date.now();
      const from = new Date(now - RANGE_MS[range]).toISOString();
      const to = new Date(now + 5000).toISOString();
      const result = await apiClient.getDeviceHistory(deviceId, { from, to });
      setSamples(result);
    } catch (err) {
      setHistoryError(err instanceof Error ? err.message : String(err));
    } finally {
      setHistoryLoading(false);
    }
  }, [deviceId, range]);

  const loadAlarmHistory = useCallback(async () => {
    if (!deviceId) {
      setAlarmHistory([]);
      return;
    }

    setAlarmHistoryLoading(true);
    setAlarmHistoryError(null);
    try {
      const result = await apiClient.getAlarmHistory(deviceId, 100);
      setAlarmHistory(result);
    } catch (err) {
      setAlarmHistoryError(err instanceof Error ? err.message : String(err));
    } finally {
      setAlarmHistoryLoading(false);
    }
  }, [deviceId]);

  useEffect(() => {
    void loadTelemetryHistory();
  }, [loadTelemetryHistory]);

  useEffect(() => {
    if (activeTab === 'alarmHistory') {
      void loadAlarmHistory();
    }
  }, [activeTab, loadAlarmHistory, alarmEventSeq]);

  // Append live numeric SignalR samples into the active time window.
  useEffect(() => {
    if (!latestParameterEvent || !deviceId || latestParameterEvent.deviceId !== deviceId) {
      return;
    }
    const { parameter } = latestParameterEvent;
    if (!parameter.isValid) {
      return;
    }
    const numericValue = toFiniteNumber(parameter.value);
    if (numericValue === null) {
      return;
    }

    const incomingSample: TelemetrySample = {
      deviceId: latestParameterEvent.deviceId,
      parameterId: parameter.id,
      numericValue,
      timestamp: parameter.timestamp,
    };

    const cutoffMs = Date.now() - RANGE_MS[range];
    setSamples((prev) => {
      const exists = prev.some(
        (s) =>
          s.parameterId === incomingSample.parameterId &&
          s.timestamp === incomingSample.timestamp &&
          s.numericValue === incomingSample.numericValue,
      );
      if (exists) {
        return prev;
      }
      const next = prev.filter((s) => new Date(s.timestamp).getTime() >= cutoffMs);
      next.push(incomingSample);
      return next;
    });
  }, [latestParameterEvent, deviceId, range]);

  const parameterMeta = useMemo(() => {
    const map = new Map<string, Parameter>();
    for (const param of parameters) {
      map.set(param.id, param);
    }
    return map;
  }, [parameters]);

  const seriesByParameter = useMemo(() => {
    const grouped = new Map<string, ChartPoint[]>();
    for (const sample of samples) {
      const timeMs = new Date(sample.timestamp).getTime();
      if (!Number.isFinite(timeMs)) continue;
      let list = grouped.get(sample.parameterId);
      if (!list) {
        list = [];
        grouped.set(sample.parameterId, list);
      }
      list.push({ timeMs, value: sample.numericValue });
    }

    for (const list of grouped.values()) {
      list.sort((a, b) => a.timeMs - b.timeMs);
    }

    return Array.from(grouped.entries()).sort(([a], [b]) => a.localeCompare(b));
  }, [samples]);

  if (!device) {
    return null;
  }

  return (
    <section className="panel detail-panel">
      <div className="panel-header">
        <div>
          <h2>Device Detail &amp; History</h2>
          <p className="panel-subtitle">
            {device.name} ({device.id})
          </p>
        </div>

        <div className="detail-tabs" role="tablist" aria-label="Device detail tabs">
          <button
            type="button"
            role="tab"
            aria-selected={activeTab === 'charts'}
            className={`btn btn-sm ${activeTab === 'charts' ? 'btn-primary' : 'btn-secondary'}`}
            onClick={() => setActiveTab('charts')}
          >
            Telemetry Charts
          </button>
          <button
            type="button"
            role="tab"
            aria-selected={activeTab === 'alarmHistory'}
            className={`btn btn-sm ${activeTab === 'alarmHistory' ? 'btn-primary' : 'btn-secondary'}`}
            onClick={() => setActiveTab('alarmHistory')}
          >
            Alarm History
          </button>
        </div>
      </div>

      {activeTab === 'charts' ? (
        <>
          <div className="chart-toolbar">
            <div className="level-tabs" role="group" aria-label="Time range selector">
              {RANGE_LABELS.map((key) => (
                <button
                  key={key}
                  type="button"
                  className={`btn btn-sm ${range === key ? 'btn-primary' : 'btn-secondary'}`}
                  onClick={() => setRange(key)}
                >
                  {key}
                </button>
              ))}
            </div>
            <button
              type="button"
              className="btn btn-secondary btn-sm"
              disabled={historyLoading}
              onClick={() => void loadTelemetryHistory()}
            >
              {historyLoading ? 'Loading…' : 'Refresh'}
            </button>
          </div>

          {historyError && <p className="inline-error">{historyError}</p>}

          {seriesByParameter.length === 0 ? (
            <p className="empty-state">
              {historyLoading
                ? 'Loading telemetry history…'
                : `No numeric telemetry samples recorded in the last ${range} for ${device.name}.`}
            </p>
          ) : (
            <div className="charts-grid">
              {seriesByParameter.map(([parameterId, points], index) => {
                const meta = parameterMeta.get(parameterId);
                const color = LINE_COLORS[index % LINE_COLORS.length];
                const latest = points[points.length - 1];
                let minVal = points[0].value;
                let maxVal = points[0].value;
                for (const pt of points) {
                  if (pt.value < minVal) minVal = pt.value;
                  if (pt.value > maxVal) maxVal = pt.value;
                }
                const unit = meta?.unit ? ` ${meta.unit}` : '';

                return (
                  <article key={parameterId} className="chart-card">
                    <div className="chart-card-header">
                      <div>
                        <h3>{meta?.name ?? parameterId}</h3>
                        <span className="mono muted">{parameterId}</span>
                      </div>
                      <div className="chart-stats mono">
                        <span className="value-cell">
                          {latest.value.toFixed(2).replace(/\.00$/, '')}
                          {unit}
                        </span>
                        <span className="muted">
                          min {minVal.toFixed(1)} · max {maxVal.toFixed(1)}
                        </span>
                      </div>
                    </div>

                    <div className="chart-canvas">
                      <ResponsiveContainer width="100%" height={210}>
                        <LineChart data={points} margin={{ top: 8, right: 12, left: -12, bottom: 4 }}>
                          <CartesianGrid stroke="#2a3545" strokeDasharray="3 3" />
                          <XAxis
                            dataKey="timeMs"
                            type="number"
                            domain={['dataMin', 'dataMax']}
                            tickFormatter={(val: number) => formatTickTime(val, range)}
                            stroke="#8b9bb0"
                            tick={{ fontSize: 11, fill: '#8b9bb0' }}
                          />
                          <YAxis
                            domain={['auto', 'auto']}
                            stroke="#8b9bb0"
                            tick={{ fontSize: 11, fill: '#8b9bb0' }}
                            width={52}
                          />
                          <Tooltip
                            contentStyle={{
                              backgroundColor: '#141b24',
                              border: '1px solid #2a3545',
                              borderRadius: '8px',
                              color: '#e6edf3',
                              fontSize: '0.78rem',
                            }}
                            labelFormatter={(label) => new Date(Number(label)).toLocaleTimeString()}
                            formatter={(val) => [`${Number(val).toFixed(2)}${unit}`, meta?.name ?? parameterId]}
                          />
                          <Line
                            type="monotone"
                            dataKey="value"
                            stroke={color}
                            strokeWidth={2}
                            dot={false}
                            isAnimationActive={false}
                          />
                        </LineChart>
                      </ResponsiveContainer>
                    </div>
                  </article>
                );
              })}
            </div>
          )}
        </>
      ) : (
        <>
          <div className="chart-toolbar">
            <span className="muted mono">{alarmHistory.length} event(s) (limit 100)</span>
            <button
              type="button"
              className="btn btn-secondary btn-sm"
              disabled={alarmHistoryLoading}
              onClick={() => void loadAlarmHistory()}
            >
              {alarmHistoryLoading ? 'Loading…' : 'Refresh'}
            </button>
          </div>

          {alarmHistoryError && <p className="inline-error">{alarmHistoryError}</p>}

          {alarmHistory.length === 0 ? (
            <p className="empty-state">
              {alarmHistoryLoading
                ? 'Loading alarm history…'
                : `No alarm history recorded yet for ${device.name}.`}
            </p>
          ) : (
            <div className="table-wrap">
              <table>
                <thead>
                  <tr>
                    <th>Severity</th>
                    <th>State</th>
                    <th>Alarm ID</th>
                    <th>Message</th>
                    <th>Raised At</th>
                    <th>Acked At</th>
                    <th>Cleared At</th>
                  </tr>
                </thead>
                <tbody>
                  {alarmHistory.map((entry) => (
                    <tr key={entry.id}>
                      <td>
                        <span className={`badge ${SEVERITY_CLASS[entry.severity]}`}>
                          {entry.severity}
                        </span>
                      </td>
                      <td>
                        <span className={`badge ${STATE_CLASS[entry.state]}`}>
                          {entry.state}
                        </span>
                      </td>
                      <td className="mono">{entry.alarmId}</td>
                      <td>{entry.message}</td>
                      <td className="mono muted">{formatTimestamp(entry.raisedAt)}</td>
                      <td className="mono muted">{formatTimestamp(entry.ackedAt)}</td>
                      <td className="mono muted">{formatTimestamp(entry.clearedAt)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </>
      )}
    </section>
  );
}
