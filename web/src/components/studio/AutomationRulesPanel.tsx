import { useState, type FormEvent } from 'react';
import type {
  AuthStatus,
  AutomationActionKind,
  AutomationActionSpec,
  AutomationComparisonOperator,
  AutomationExecutionRecord,
  AutomationRule,
  AutomationTriggerKind,
  DeviceSummary,
  RoutingSalvo,
  TallyState,
  UpsertAutomationRuleRequest,
} from '../../types/broadcast';

interface AutomationRulesPanelProps {
  devices: DeviceSummary[];
  salvos: RoutingSalvo[];
  rules: AutomationRule[];
  executions: AutomationExecutionRecord[];
  authStatus: AuthStatus | null;
  onSaveRule: (id: string | null, payload: UpsertAutomationRuleRequest) => Promise<void>;
  onDeleteRule: (id: string) => Promise<void>;
  onTestRule: (id: string, dryRun: boolean) => Promise<AutomationExecutionRecord>;
  onRefresh: () => Promise<void>;
}

function emptyAction(defaultDeviceId: string, defaultSalvoId: string): AutomationActionSpec {
  return {
    kind: defaultSalvoId ? 'ExecuteSalvo' : 'RouteCrosspoint',
    salvoId: defaultSalvoId || null,
    targetDeviceId: defaultDeviceId || null,
    destinationIndex: 0,
    sourceIndex: 0,
    level: 'Video',
    lockState: true,
    tallyIndex: 0,
    tallyScreen: 0,
    tallyText: 'AUTO',
    tallyState: 'Amber',
  };
}

export function AutomationRulesPanel({
  devices,
  salvos,
  rules,
  executions,
  authStatus,
  onSaveRule,
  onDeleteRule,
  onTestRule,
  onRefresh,
}: AutomationRulesPanelProps) {
  const isAdmin = !authStatus?.authEnabled || authStatus.role === 'Admin';
  const defaultDeviceId = devices[0]?.id ?? '';
  const defaultSalvoId = salvos[0]?.id ?? '';

  const [editingId, setEditingId] = useState<string | null>(null);
  const [name, setName] = useState('');
  const [enabled, setEnabled] = useState(true);
  const [sourceDeviceId, setSourceDeviceId] = useState(defaultDeviceId);
  const [triggerKind, setTriggerKind] = useState<AutomationTriggerKind>('SignalLos');
  const [alarmCode, setAlarmCode] = useState('');
  const [parameterId, setParameterId] = useState('');
  const [comparisonOperator, setComparisonOperator] = useState<AutomationComparisonOperator>('Gte');
  const [thresholdValue, setThresholdValue] = useState(75);
  const [portIndex, setPortIndex] = useState<string>('0');
  const [holdOffSeconds, setHoldOffSeconds] = useState(3);
  const [cooldownSeconds, setCooldownSeconds] = useState(30);
  const [actions, setActions] = useState<AutomationActionSpec[]>([emptyAction(defaultDeviceId, defaultSalvoId)]);
  const [busy, setBusy] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [lastTestResult, setLastTestResult] = useState<AutomationExecutionRecord | null>(null);

  const resetForm = () => {
    setEditingId(null);
    setName('');
    setEnabled(true);
    setSourceDeviceId(devices[0]?.id ?? '');
    setTriggerKind('SignalLos');
    setAlarmCode('');
    setParameterId('');
    setComparisonOperator('Gte');
    setThresholdValue(75);
    setPortIndex('0');
    setHoldOffSeconds(3);
    setCooldownSeconds(30);
    setActions([emptyAction(devices[0]?.id ?? '', salvos[0]?.id ?? '')]);
    setError(null);
  };

  const handleEdit = (rule: AutomationRule) => {
    setEditingId(rule.id);
    setName(rule.name);
    setEnabled(rule.enabled);
    setSourceDeviceId(rule.sourceDeviceId);
    setTriggerKind(rule.triggerKind);
    setAlarmCode(rule.alarmCode ?? '');
    setParameterId(rule.parameterId ?? '');
    setComparisonOperator(rule.comparisonOperator ?? 'Gte');
    setThresholdValue(rule.thresholdValue ?? 0);
    setPortIndex(rule.portIndex === null || rule.portIndex === undefined ? '' : String(rule.portIndex));
    setHoldOffSeconds(rule.holdOffSeconds);
    setCooldownSeconds(rule.cooldownSeconds);
    setActions(rule.actions.map((a) => ({ ...a })));
    setError(null);
  };

  const updateAction = (idx: number, patch: Partial<AutomationActionSpec>) => {
    setActions((prev) => prev.map((a, i) => (i === idx ? { ...a, ...patch } : a)));
  };

  const handleSubmit = async (e: FormEvent) => {
    e.preventDefault();
    if (!isAdmin) return;
    setBusy('save');
    setError(null);
    try {
      const payload: UpsertAutomationRuleRequest = {
        id: editingId ?? undefined,
        name: name.trim(),
        enabled,
        sourceDeviceId: sourceDeviceId.trim(),
        triggerKind,
        alarmCode: triggerKind === 'AlarmActive' ? alarmCode.trim() || null : null,
        parameterId: triggerKind === 'ParameterThreshold' ? parameterId.trim() || null : null,
        comparisonOperator: triggerKind === 'ParameterThreshold' ? comparisonOperator : null,
        thresholdValue: triggerKind === 'ParameterThreshold' ? Number(thresholdValue) : null,
        portIndex: triggerKind === 'SignalLos' && portIndex.trim() !== '' ? Number(portIndex) : null,
        holdOffSeconds: Math.max(0, Number(holdOffSeconds) || 0),
        cooldownSeconds: Math.max(0, Number(cooldownSeconds) || 0),
        actions,
      };
      await onSaveRule(editingId, payload);
      resetForm();
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusy(null);
    }
  };

  const handleToggleEnabled = async (rule: AutomationRule) => {
    if (!isAdmin) return;
    setBusy(`toggle:${rule.id}`);
    setError(null);
    try {
      await onSaveRule(rule.id, { ...rule, enabled: !rule.enabled });
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusy(null);
    }
  };

  const handleTest = async (ruleId: string, dryRun: boolean) => {
    if (!isAdmin) return;
    setBusy(`test:${ruleId}`);
    setError(null);
    try {
      const result = await onTestRule(ruleId, dryRun);
      setLastTestResult(result);
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusy(null);
    }
  };

  const handleDelete = async (ruleId: string) => {
    if (!isAdmin) return;
    setBusy(`del:${ruleId}`);
    setError(null);
    try {
      await onDeleteRule(ruleId);
      if (editingId === ruleId) resetForm();
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusy(null);
    }
  };

  return (
    <section className="panel auto-panel">
      <div className="panel-header">
        <div>
          <h2>Automation Rules &amp; Auto-Failover</h2>
          <p className="panel-subtitle">
            Declarative Trigger → Action rules with hold-off and cooldown hysteresis ({rules.length} rules)
          </p>
        </div>
        <button type="button" className="btn btn-secondary btn-sm" onClick={() => void onRefresh()}>
          Refresh
        </button>
      </div>

      {error && <p className="inline-error">{error}</p>}

      {lastTestResult && (
        <div className={`auto-test-banner ${lastTestResult.allSucceeded ? 'auto-ok' : 'auto-fail'}`}>
          <strong>
            {lastTestResult.dryRun ? 'DRY-RUN' : 'EXECUTED'} — {lastTestResult.ruleName}:
          </strong>{' '}
          {lastTestResult.actionResults.map((r) => `${r.kind}: ${r.message}`).join(' | ')}
        </div>
      )}

      {isAdmin ? (
        <form className="auto-form" onSubmit={(e) => void handleSubmit(e)}>
          <div className="auto-form-grid">
            <label className="inspector-field">
              <span>Rule Name</span>
              <input
                type="text"
                required
                value={name}
                placeholder="e.g. RX-1 LOS Failover"
                onChange={(e) => setName(e.target.value)}
              />
            </label>
            <label className="inspector-field">
              <span>Source Device</span>
              <select value={sourceDeviceId} onChange={(e) => setSourceDeviceId(e.target.value)} required>
                {devices.map((d) => (
                  <option key={d.id} value={d.id}>
                    {d.name} ({d.id})
                  </option>
                ))}
              </select>
            </label>
            <label className="inspector-field">
              <span>Trigger Kind</span>
              <select
                value={triggerKind}
                onChange={(e) => setTriggerKind(e.target.value as AutomationTriggerKind)}
              >
                <option value="SignalLos">Signal LOS</option>
                <option value="ConnectionLost">Connection Lost</option>
                <option value="AlarmActive">Alarm Active</option>
                <option value="ParameterThreshold">Parameter Threshold</option>
              </select>
            </label>
            <label className="inspector-field">
              <span>Hold-Off (s)</span>
              <input
                type="number"
                min={0}
                value={holdOffSeconds}
                onChange={(e) => setHoldOffSeconds(Math.max(0, Number(e.target.value) || 0))}
              />
            </label>
            <label className="inspector-field">
              <span>Cooldown (s)</span>
              <input
                type="number"
                min={0}
                value={cooldownSeconds}
                onChange={(e) => setCooldownSeconds(Math.max(0, Number(e.target.value) || 0))}
              />
            </label>
            {triggerKind === 'AlarmActive' && (
              <label className="inspector-field">
                <span>Alarm Code (optional)</span>
                <input
                  type="text"
                  value={alarmCode}
                  placeholder="TEMP_HIGH"
                  onChange={(e) => setAlarmCode(e.target.value)}
                />
              </label>
            )}
            {triggerKind === 'SignalLos' && (
              <label className="inspector-field">
                <span>Port Index (optional)</span>
                <input
                  type="number"
                  min={0}
                  value={portIndex}
                  placeholder="Any port"
                  onChange={(e) => setPortIndex(e.target.value)}
                />
              </label>
            )}
            {triggerKind === 'ParameterThreshold' && (
              <>
                <label className="inspector-field">
                  <span>Parameter ID</span>
                  <input
                    type="text"
                    required
                    value={parameterId}
                    placeholder="cpu_temp"
                    onChange={(e) => setParameterId(e.target.value)}
                  />
                </label>
                <label className="inspector-field">
                  <span>Operator</span>
                  <select
                    value={comparisonOperator}
                    onChange={(e) => setComparisonOperator(e.target.value as AutomationComparisonOperator)}
                  >
                    <option value="Gt">&gt;</option>
                    <option value="Gte">&gt;=</option>
                    <option value="Lt">&lt;</option>
                    <option value="Lte">&lt;=</option>
                    <option value="Eq">==</option>
                  </select>
                </label>
                <label className="inspector-field">
                  <span>Threshold</span>
                  <input
                    type="number"
                    step="any"
                    required
                    value={thresholdValue}
                    onChange={(e) => setThresholdValue(Number(e.target.value))}
                  />
                </label>
              </>
            )}
          </div>

          <div className="auto-actions-editor">
            <div className="auto-actions-header">
              <strong>Actions ({actions.length})</strong>
              <button
                type="button"
                className="btn btn-secondary btn-sm"
                onClick={() => setActions((prev) => [...prev, emptyAction(defaultDeviceId, defaultSalvoId)])}
              >
                + Add Action
              </button>
            </div>
            {actions.map((action, idx) => (
              <div key={idx} className="auto-action-row">
                <select
                  value={action.kind}
                  onChange={(e) => updateAction(idx, { kind: e.target.value as AutomationActionKind })}
                >
                  <option value="ExecuteSalvo">Execute Salvo</option>
                  <option value="RouteCrosspoint">Route Crosspoint</option>
                  <option value="SendTally">Send Tally / UMD</option>
                  <option value="LockOutput">Lock / Unlock Output</option>
                </select>
                {action.kind === 'ExecuteSalvo' && (
                  <select
                    value={action.salvoId ?? ''}
                    onChange={(e) => updateAction(idx, { salvoId: e.target.value })}
                  >
                    <option value="">Select salvo…</option>
                    {salvos.map((s) => (
                      <option key={s.id} value={s.id}>
                        {s.name}
                      </option>
                    ))}
                  </select>
                )}
                {action.kind !== 'ExecuteSalvo' && (
                  <select
                    value={action.targetDeviceId ?? ''}
                    onChange={(e) => updateAction(idx, { targetDeviceId: e.target.value })}
                  >
                    <option value="">Target device…</option>
                    {devices.map((d) => (
                      <option key={d.id} value={d.id}>
                        {d.name}
                      </option>
                    ))}
                  </select>
                )}
                {action.kind === 'RouteCrosspoint' && (
                  <>
                    <input
                      type="number"
                      min={0}
                      className="vh-num-input"
                      title="Destination index"
                      value={action.destinationIndex ?? 0}
                      onChange={(e) => updateAction(idx, { destinationIndex: Number(e.target.value) })}
                    />
                    <input
                      type="number"
                      min={0}
                      className="vh-num-input"
                      title="Source index"
                      value={action.sourceIndex ?? 0}
                      onChange={(e) => updateAction(idx, { sourceIndex: Number(e.target.value) })}
                    />
                  </>
                )}
                {action.kind === 'SendTally' && (
                  <>
                    <input
                      type="number"
                      min={0}
                      className="vh-num-input"
                      title="UMD index"
                      value={action.tallyIndex ?? 0}
                      onChange={(e) => updateAction(idx, { tallyIndex: Number(e.target.value) })}
                    />
                    <input
                      type="text"
                      placeholder="UMD Text"
                      value={action.tallyText ?? ''}
                      onChange={(e) => updateAction(idx, { tallyText: e.target.value })}
                    />
                    <select
                      value={action.tallyState ?? 'Amber'}
                      onChange={(e) => updateAction(idx, { tallyState: e.target.value as TallyState })}
                    >
                      <option value="Red">Red</option>
                      <option value="Green">Green</option>
                      <option value="Amber">Amber</option>
                      <option value="Off">Off</option>
                    </select>
                  </>
                )}
                {action.kind === 'LockOutput' && (
                  <>
                    <input
                      type="number"
                      min={0}
                      className="vh-num-input"
                      title="Destination index"
                      value={action.destinationIndex ?? 0}
                      onChange={(e) => updateAction(idx, { destinationIndex: Number(e.target.value) })}
                    />
                    <select
                      value={action.lockState === false ? 'unlock' : 'lock'}
                      onChange={(e) => updateAction(idx, { lockState: e.target.value === 'lock' })}
                    >
                      <option value="lock">Lock</option>
                      <option value="unlock">Unlock</option>
                    </select>
                  </>
                )}
                {actions.length > 1 && (
                  <button
                    type="button"
                    className="btn btn-danger btn-sm"
                    onClick={() => setActions((prev) => prev.filter((_, i) => i !== idx))}
                  >
                    ×
                  </button>
                )}
              </div>
            ))}
          </div>

          <div className="vh-badge-row">
            <label className="auto-checkbox">
              <input
                type="checkbox"
                checked={enabled}
                onChange={(e) => setEnabled(e.target.checked)}
              />
              Enabled
            </label>
            <button type="submit" className="btn btn-primary btn-sm" disabled={busy === 'save'}>
              {editingId ? 'Update Rule' : 'Create Rule'}
            </button>
            {editingId && (
              <button type="button" className="btn btn-secondary btn-sm" onClick={resetForm}>
                Cancel
              </button>
            )}
          </div>
        </form>
      ) : (
        <p className="muted">Read-only mode: Admin role is required to manage or test automation rules.</p>
      )}

      <div className="table-wrap">
        <table>
          <thead>
            <tr>
              <th>Rule</th>
              <th>Trigger</th>
              <th>Hysteresis</th>
              <th>Status</th>
              <th>Actions</th>
            </tr>
          </thead>
          <tbody>
            {rules.length === 0 ? (
              <tr>
                <td colSpan={5} className="muted">No automation rules configured yet.</td>
              </tr>
            ) : (
              rules.map((rule) => (
                <tr key={rule.id}>
                  <td>
                    <strong>{rule.name}</strong>
                    <div className="mono muted">{rule.sourceDeviceId}</div>
                  </td>
                  <td className="mono">{rule.triggerKind}</td>
                  <td className="mono">
                    {rule.holdOffSeconds}s / {rule.cooldownSeconds}s
                  </td>
                  <td>
                    <span className={`badge ${rule.enabled ? 'badge-connected' : 'badge-warning'}`}>
                      {rule.enabled ? 'Enabled' : 'Disabled'}
                    </span>
                  </td>
                  <td className="vh-lock-actions">
                    {isAdmin && (
                      <>
                        <button
                          type="button"
                          className="btn btn-secondary btn-sm"
                          disabled={busy === `toggle:${rule.id}`}
                          onClick={() => void handleToggleEnabled(rule)}
                        >
                          {rule.enabled ? 'Disable' : 'Enable'}
                        </button>
                        <button
                          type="button"
                          className="btn btn-secondary btn-sm"
                          onClick={() => handleEdit(rule)}
                        >
                          Edit
                        </button>
                        <button
                          type="button"
                          className="btn btn-secondary btn-sm"
                          disabled={busy === `test:${rule.id}`}
                          onClick={() => void handleTest(rule.id, true)}
                        >
                          Dry-Run
                        </button>
                        <button
                          type="button"
                          className="btn btn-primary btn-sm"
                          disabled={busy === `test:${rule.id}`}
                          onClick={() => void handleTest(rule.id, false)}
                        >
                          Run Now
                        </button>
                        <button
                          type="button"
                          className="btn btn-danger btn-sm"
                          disabled={busy === `del:${rule.id}`}
                          onClick={() => void handleDelete(rule.id)}
                        >
                          Delete
                        </button>
                      </>
                    )}
                  </td>
                </tr>
              ))
            )}
          </tbody>
        </table>
      </div>

      <div>
        <h3>Recent Executions ({executions.length})</h3>
        <div className="table-wrap">
          <table>
            <thead>
              <tr>
                <th>Time</th>
                <th>Rule</th>
                <th>Trigger</th>
                <th>Result</th>
                <th>Details</th>
              </tr>
            </thead>
            <tbody>
              {executions.length === 0 ? (
                <tr>
                  <td colSpan={5} className="muted">No executions recorded yet.</td>
                </tr>
              ) : (
                executions.map((ex) => (
                  <tr key={ex.id}>
                    <td className="mono">{new Date(ex.executedAt).toLocaleString()}</td>
                    <td>{ex.ruleName}</td>
                    <td className="mono">{ex.triggerSummary}</td>
                    <td>
                      <span className={`badge ${ex.allSucceeded ? 'badge-connected' : 'badge-critical'}`}>
                        {ex.dryRun ? 'DRY-RUN' : ex.allSucceeded ? 'OK' : 'FAILED'}
                      </span>
                    </td>
                    <td className="mono">
                      {ex.actionResults.map((r) => `${r.kind}:${r.message}`).join(' | ')}
                    </td>
                  </tr>
                ))
              )}
            </tbody>
          </table>
        </div>
      </div>
    </section>
  );
}
