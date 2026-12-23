# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-23
- **Rama / HEAD base**: `master` (`ae3ef8f` — **SIG-1** y **SIG-2** commiteados; **SIG-3** completo y verificado, pendiente de commit)
- **Estado general**: Roadmap evolución **10/10**, **VH-1..VH-3**, **Studio Lab** y **Signal Intelligence 3/3 (`SIG-1`, `SIG-2`, `SIG-3`)** completados.

## Última Verificación Conocida
- `dotnet build -c Release BroadcastMonitor.sln`: **0 advertencias, 0 errores** (9 proyectos; sin cambios backend en SIG-3).
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: **249/249 superadas** (0 fallidas, 0 omitidas).
- `npm test --prefix web`: **8/8 suites, 23/23 tests superados** (0 fallidos, 0 omitidos).
- `npm run build --prefix web`: **exit 0**, **0 warnings de chunk > 500 kB** (`index-D7lmr9aR.js` = `90.29 kB`).
- Auditoría `AGENTS.md`: **0** OIDs SNMP literales (`1.3.6.1`), **0** sockets en `Broadcast.Api`; `profiles/*.json` UTF-8 sin BOM válidos.

## Cambio Reciente
- **SIG-3 — Popover Técnico Flotante en Hover (`PortSignalTooltip`)**:
  - `web/src/types/broadcast.ts` + `web/src/services/apiClient.ts`: `PortTechnicalMetric`, `PortTechnicalSnapshot`, campos opcionales en `Parameter` y `getPortTelemetry(topologyId, query, signal?)`.
  - `web/src/hooks/usePortTelemetryHover.ts`: debounce `250 ms`, gracia `150 ms`, caché TTL `2 s` invalidada por `cacheVersion` (SignalR), `AbortController` y cierre con `Escape`.
  - `web/src/components/PortSignalTooltip.tsx` + `web/src/styles.css`: popover `position: fixed` con etiqueta efectiva/fija, presencia, conector (`DB9` / `BNC` / `OPT`), ruta trazada, `SignalEssence`, métricas SNMP/driver agrupadas con badge `via <device>`, alarmas activas y *Pin in Inspector*.
  - Integrado en `TopologyView.tsx` (desactivado en `kioskMode`, drag y menú contextual) y en cabeceras de `RouterMatrixPanel.tsx`.

## Próximos Pasos Candidatos
1. Hacer commit de **SIG-3**.
2. Reiniciar la instancia en ejecución (`.\run.ps1 -Stop` y `.\run.ps1`) para probar en vivo **SIG-1..SIG-3**, matriz 40×40 y conector `DB9`.
