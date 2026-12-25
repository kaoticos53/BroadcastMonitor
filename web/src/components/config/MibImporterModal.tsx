import { useEffect, useMemo, useState, type ChangeEvent, type FormEvent } from 'react';
import { apiClient } from '../../services/apiClient';
import type {
  AlarmSeverity,
  MibLibraryEntry,
  MibParsedNode,
  MibParseResult,
  SnmpAlarmCondition,
  SnmpMetricDefinition,
  SnmpProfile,
  SnmpTrapDefinition,
} from '../../types/broadcast';

interface MibImporterModalProps {
  open: boolean;
  onClose: () => void;
  onProfileSaved: (profileFileName: string) => Promise<void>;
}

interface SelectedMetricConfig {
  enabled: boolean;
  alarmEnabled: boolean;
  condition: SnmpAlarmCondition;
  threshold: string;
  severity: AlarmSeverity;
  message: string;
  portIndex: string;
}

export function MibImporterModal({ open, onClose, onProfileSaved }: MibImporterModalProps) {
  const [mibText, setMibText] = useState('');
  const [parsed, setParsed] = useState<MibParseResult | null>(null);
  const [library, setLibrary] = useState<MibLibraryEntry[]>([]);
  const [saveAsBase, setSaveAsBase] = useState(false);
  const [search, setSearch] = useState('');
  const [kindFilter, setKindFilter] = useState<'all' | 'metrics' | 'notifications'>('all');
  const [selectedMap, setSelectedMap] = useState<Record<string, SelectedMetricConfig>>({});

  const [profileId, setProfileId] = useState('custom-mib-profile');
  const [profileName, setProfileName] = useState('Custom Vendor SNMP');
  const [vendor, setVendor] = useState('Vendor');
  const [deviceType, setDeviceType] = useState('GenericSnmp');
  const [version, setVersion] = useState('v2c');
  const [pollIntervalSeconds, setPollIntervalSeconds] = useState(10);

  const [parsing, setParsing] = useState(false);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);

  const filteredNodes = useMemo(() => {
    const list = (parsed?.nodes ?? []).filter((n) => n.kind !== 'Node' && n.kind !== 'Table' && n.kind !== 'Row');
    const byKind = list.filter((n) => {
      if (kindFilter === 'metrics') return n.kind === 'Scalar' || n.kind === 'Column';
      if (kindFilter === 'notifications') return n.kind === 'Notification';
      return true;
    });
    const q = search.trim().toLowerCase();
    if (!q) return byKind;
    return byKind.filter(
      (n) =>
        n.name.toLowerCase().includes(q) ||
        n.oid.includes(q) ||
        (n.description ?? '').toLowerCase().includes(q),
    );
  }, [parsed, kindFilter, search]);

  useEffect(() => {
    if (!open) return;
    void apiClient
      .getMibLibrary()
      .then(setLibrary)
      .catch(() => setLibrary([]));
  }, [open]);

  if (!open) return null;

  const runParse = async (files: { fileName: string; content: string }[]) => {
    setParsing(true);
    setError(null);
    setNotice(null);
    try {
      if (saveAsBase) {
        await apiClient.saveMibLibrary(files);
        const updatedLib = await apiClient.getMibLibrary();
        setLibrary(updatedLib);
      }
      const res = await apiClient.parseMibs(files);
      setParsed(res);
      if (res.modules[0]) {
        const slug = res.modules[0]
          .toLowerCase()
          .replace(/[^a-z0-9_-]+/g, '-')
          .replace(/^-+|-+$/g, '')
          .slice(0, 48);
        if (slug) {
          setProfileId(slug);
          setProfileName(res.modules[0]);
        }
      }

      const nextSelected: Record<string, SelectedMetricConfig> = {};
      for (const n of res.nodes) {
        if (n.kind === 'Scalar' || n.kind === 'Column' || n.kind === 'Notification') {
          nextSelected[`${n.name}|${n.oid}`] = {
            enabled: false,
            alarmEnabled: false,
            condition: 'Equals',
            threshold: n.enumMap ? Object.keys(n.enumMap)[0] ?? '1' : '1',
            severity: 'Warning',
            message: `${n.name} alarm triggered`,
            portIndex: '',
          };
        }
      }
      setSelectedMap(nextSelected);
      setNotice(`Parseados ${res.nodes.length} símbolos en ${res.modules.join(', ')}.`);
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setParsing(false);
    }
  };

  const handleFileUpload = async (e: ChangeEvent<HTMLInputElement>) => {
    const fileList = e.target.files;
    if (!fileList || fileList.length === 0) return;
    const files: { fileName: string; content: string }[] = [];
    for (const file of Array.from(fileList)) {
      files.push({ fileName: file.name, content: await file.text() });
    }
    setMibText(files.map((f) => f.content).join('\n\n'));
    await runParse(files);
  };

  const toggleNode = (node: MibParsedNode) => {
    const key = `${node.name}|${node.oid}`;
    setSelectedMap((prev) => ({
      ...prev,
      [key]: {
        ...(prev[key] ?? {
          enabled: false,
          alarmEnabled: false,
          condition: 'Equals',
          threshold: '1',
          severity: 'Warning',
          message: `${node.name} alarm triggered`,
          portIndex: '',
        }),
        enabled: !(prev[key]?.enabled ?? false),
      },
    }));
  };

  const updateConfig = (node: MibParsedNode, patch: Partial<SelectedMetricConfig>) => {
    const key = `${node.name}|${node.oid}`;
    setSelectedMap((prev) => ({
      ...prev,
      [key]: { ...prev[key], ...patch },
    }));
  };

  const selectedNodes = (parsed?.nodes ?? []).filter((n) => selectedMap[`${n.name}|${n.oid}`]?.enabled);

  const handleSave = async (e: FormEvent) => {
    e.preventDefault();
    if (selectedNodes.length === 0) {
      setError('Selecciona al menos una variable o trap del MIB.');
      return;
    }

    setSaving(true);
    setError(null);
    try {
      const metrics: SnmpMetricDefinition[] = [];
      const traps: SnmpTrapDefinition[] = [];

      for (const n of selectedNodes) {
        const cfg = selectedMap[`${n.name}|${n.oid}`];
        if (n.kind === 'Notification') {
          traps.push({
            trapOid: n.oid,
            name: n.name,
            severity: cfg.severity,
            message: cfg.message || n.description || n.name,
            code: n.name.toUpperCase(),
          });
        } else {
          metrics.push({
            id: n.name.replace(/[^a-zA-Z0-9_]/g, '_').toLowerCase(),
            name: n.name,
            oid: n.oid,
            mode: n.suggestedQueryMode,
            dataType: n.suggestedDataType,
            unit: n.unit ?? null,
            enumMap: n.enumMap ?? null,
            portIndex: cfg.portIndex !== '' ? Number(cfg.portIndex) : null,
            alarmRule: cfg.alarmEnabled
              ? {
                  condition: cfg.condition,
                  threshold: cfg.threshold,
                  severity: cfg.severity,
                  message: cfg.message,
                  code: n.name.toUpperCase(),
                }
              : null,
          });
        }
      }

      const profile: SnmpProfile = {
        profileId: profileId.trim(),
        name: profileName.trim(),
        deviceType: deviceType.trim() || 'GenericSnmp',
        vendor: vendor.trim() || null,
        version,
        defaultPort: 161,
        pollIntervalSeconds,
        metrics,
        traps,
      };

      const saved = await apiClient.saveSnmpProfile(profile.profileId, profile);
      await onProfileSaved(`${saved.profileId}.json`);
      onClose();
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setSaving(false);
    }
  };

  return (
    <div
      className="modal-backdrop"
      role="dialog"
      aria-modal="true"
      aria-label="Importador MIB SNMP (SMIv1/SMIv2)"
    >
      <div className="modal-card catalog-editor-modal">
        <div className="catalog-editor-header">
          <div>
            <h2>Importador MIB → Perfil SNMP</h2>
            <p className="muted-xs">
              Sube ficheros .mib / .my del fabricante para extraer OIDs, enums y traps y generar un perfil JSON en /profiles.
            </p>
          </div>
          <button type="button" className="btn btn-secondary btn-sm" onClick={onClose}>
            Cerrar
          </button>
        </div>

        {error && <p className="inline-error">{error}</p>}
        {notice && <p className="inline-notice">{notice}</p>}
        {parsed?.missingModules && parsed.missingModules.length > 0 && (
          <p className="inline-error">
            Módulos base faltantes (IMPORTS): {parsed.missingModules.join(', ')} — súbelos como MIB base para resolver todos los OIDs.
          </p>
        )}

        <div className="catalog-editor-body">
          <aside className="catalog-sidebar">
            <label className="btn btn-primary btn-sm" style={{ textAlign: 'center', cursor: 'pointer' }}>
              Cargar ficheros .mib / .my
              <input
                type="file"
                accept=".mib,.my,.txt"
                multiple
                hidden
                onChange={(e) => void handleFileUpload(e)}
              />
            </label>
            <label className="bc-checkbox-row" style={{ fontSize: '0.75rem' }}>
              <input
                type="checkbox"
                checked={saveAsBase}
                onChange={(e) => setSaveAsBase(e.target.checked)}
              />
              <span>Guardar en biblioteca base (/mibs)</span>
            </label>
            <textarea
              rows={6}
              className="mono"
              placeholder="O pega aquí el texto del fichero MIB (SMIv1/SMIv2)…"
              value={mibText}
              onChange={(e) => setMibText(e.target.value)}
              style={{ fontSize: '0.72rem', resize: 'vertical' }}
            />
            <button
              type="button"
              className="btn btn-secondary btn-sm"
              disabled={parsing || !mibText.trim()}
              onClick={() => void runParse([{ fileName: 'pasted.mib', content: mibText }])}
            >
              {parsing ? 'Analizando…' : 'Analizar texto MIB'}
            </button>

            <div className="catalog-ports-header" style={{ marginTop: '0.25rem' }}>
              <strong style={{ fontSize: '0.74rem' }}>Biblioteca base ({library.length})</strong>
            </div>
            <div className="catalog-list" style={{ maxHeight: '140px' }}>
              {library.length === 0 ? (
                <span className="muted-xs">Sin MIBs base guardados.</span>
              ) : (
                library.map((entry) => (
                  <div
                    key={entry.fileName}
                    className="catalog-list-item"
                    style={{ flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center' }}
                  >
                    <div style={{ minWidth: 0 }}>
                      <div className="catalog-list-title">{entry.moduleName}</div>
                      <div className="catalog-list-meta mono">{entry.fileName}</div>
                    </div>
                    <button
                      type="button"
                      className="bc-tree-action-btn bc-tree-action-danger"
                      title={`Eliminar ${entry.fileName}`}
                      onClick={() => {
                        void apiClient
                          .deleteMibLibraryFile(entry.fileName)
                          .then(() => apiClient.getMibLibrary())
                          .then(setLibrary);
                      }}
                    >
                      ✕
                    </button>
                  </div>
                ))
              )}
            </div>

            {parsed && parsed.warnings.length > 0 && (
              <div className="muted-xs" style={{ color: '#fbbf24', overflowY: 'auto', maxHeight: '100px' }}>
                {parsed.warnings.slice(0, 5).join(' · ')}
              </div>
            )}
          </aside>

          <form className="catalog-editor-form" onSubmit={(e) => void handleSave(e)}>
            <div className="catalog-editor-scroll">
              <div className="catalog-meta-grid">
                <label>
                  Profile ID
                  <input
                    type="text"
                    required
                    value={profileId}
                    onChange={(e) => setProfileId(e.target.value)}
                  />
                </label>
                <label>
                  Nombre del Perfil
                  <input
                    type="text"
                    required
                    value={profileName}
                    onChange={(e) => setProfileName(e.target.value)}
                  />
                </label>
                <label>
                  Fabricante
                  <input
                    type="text"
                    value={vendor}
                    onChange={(e) => setVendor(e.target.value)}
                  />
                </label>
                <label>
                  Tipo de Equipo
                  <input
                    type="text"
                    value={deviceType}
                    onChange={(e) => setDeviceType(e.target.value)}
                  />
                </label>
                <label>
                  Versión SNMP
                  <select value={version} onChange={(e) => setVersion(e.target.value)}>
                    <option value="v2c">SNMP v2c</option>
                    <option value="v1">SNMP v1</option>
                    <option value="v3">SNMP v3</option>
                  </select>
                </label>
                <label>
                  Polling (seg)
                  <input
                    type="number"
                    min={1}
                    value={pollIntervalSeconds}
                    onChange={(e) => setPollIntervalSeconds(Math.max(1, Number(e.target.value) || 10))}
                  />
                </label>
              </div>

              <div className="catalog-ports-header">
                <input
                  type="search"
                  placeholder="Filtrar variables o traps por nombre / OID…"
                  value={search}
                  onChange={(e) => setSearch(e.target.value)}
                  style={{ flex: '1 1 auto' }}
                />
                <div className="bc-filter-pills">
                  {(['all', 'metrics', 'notifications'] as const).map((k) => (
                    <button
                      key={k}
                      type="button"
                      className={`bc-filter-pill ${kindFilter === k ? 'bc-filter-pill-active' : ''}`}
                      onClick={() => setKindFilter(k)}
                    >
                      {k === 'all' ? 'Todos' : k === 'metrics' ? 'Variables' : 'Traps'}
                    </button>
                  ))}
                </div>
              </div>

              <div className="catalog-ports-table">
                {filteredNodes.map((n) => {
                  const key = `${n.name}|${n.oid}`;
                  const cfg = selectedMap[key];
                  const isChecked = Boolean(cfg?.enabled);
                  return (
                    <div key={key} className={`catalog-port-item ${isChecked ? 'is-expanded' : ''}`}>
                      <div className="catalog-port-summary-row">
                        <input
                          type="checkbox"
                          checked={isChecked}
                          onChange={() => toggleNode(n)}
                          aria-label={`Seleccionar ${n.name}`}
                        />
                        <strong style={{ fontSize: '0.8rem' }}>{n.name}</strong>
                        <span className="mono muted-xs">{n.oid}</span>
                        <span className="badge badge-info">{n.kind}</span>
                        <span className="mono muted-xs">
                          {n.suggestedDataType}
                          {n.unit ? ` (${n.unit})` : ''}
                        </span>
                      </div>

                      {n.description && (
                        <div className="muted-xs" style={{ marginTop: '0.2rem' }}>
                          {n.description}
                        </div>
                      )}

                      {isChecked && cfg && (
                        <div className="catalog-port-drawer">
                          <div style={{ display: 'flex', gap: '0.5rem', flexWrap: 'wrap', alignItems: 'center' }}>
                            <label style={{ display: 'flex', alignItems: 'center', gap: '0.25rem', fontSize: '0.75rem' }}>
                              <input
                                type="checkbox"
                                checked={cfg.alarmEnabled}
                                onChange={(e) => updateConfig(n, { alarmEnabled: e.target.checked })}
                              />
                              Regla de Alarma
                            </label>
                            {cfg.alarmEnabled && (
                              <>
                                <select
                                  value={cfg.condition}
                                  onChange={(e) =>
                                    updateConfig(n, { condition: e.target.value as SnmpAlarmCondition })
                                  }
                                >
                                  <option value="Equals">==</option>
                                  <option value="NotEquals">!=</option>
                                  <option value="GreaterThan">&gt;</option>
                                  <option value="LessThan">&lt;</option>
                                  <option value="GreaterThanOrEqual">&gt;=</option>
                                </select>
                                <input
                                  type="text"
                                  style={{ width: '75px' }}
                                  value={cfg.threshold}
                                  onChange={(e) => updateConfig(n, { threshold: e.target.value })}
                                  placeholder="Umbral"
                                />
                                <select
                                  value={cfg.severity}
                                  onChange={(e) =>
                                    updateConfig(n, { severity: e.target.value as AlarmSeverity })
                                  }
                                >
                                  <option value="Warning">Warning</option>
                                  <option value="Critical">Critical</option>
                                </select>
                              </>
                            )}
                            <input
                              type="number"
                              style={{ width: '80px' }}
                              placeholder="Port #"
                              value={cfg.portIndex}
                              onChange={(e) => updateConfig(n, { portIndex: e.target.value })}
                              title="Vincular con PortIndex de Signal Flow"
                            />
                          </div>
                        </div>
                      )}
                    </div>
                  );
                })}
              </div>
            </div>

            <div className="catalog-editor-footer">
              <button
                type="submit"
                className="btn btn-primary btn-sm"
                disabled={saving || selectedNodes.length === 0}
              >
                {saving
                  ? 'Guardando…'
                  : `Guardar Perfil (${selectedNodes.length} seleccionados)`}
              </button>
              <span className="muted-xs mono">profiles/{profileId || '...'}.json</span>
            </div>
          </form>
        </div>
      </div>
    </div>
  );
}
