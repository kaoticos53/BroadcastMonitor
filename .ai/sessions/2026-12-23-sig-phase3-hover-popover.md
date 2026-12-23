# Sesión 2026-12-23 — Fase SIG-3: Popover Técnico Flotante en Hover (`PortSignalTooltip`)

## Objetivo
Hacer commit de **SIG-2** (`ae3ef8f`) e implementar `.ai/specs/sig-phase3-port-technical-hover-popover.md` siguiendo SDD + TDD y las reglas de `AGENTS.md`, completando el roadmap **Signal Intelligence 3/3**.

## Cambios Clave
- **Commit SIG-2**: `ae3ef8f` (`feat(signals): implement SIG-2 declarative SNMP and driver port telemetry`).
- **`web/src/types/broadcast.ts` + `web/src/services/apiClient.ts`**: `PortTechnicalMetric`, `PortTechnicalSnapshot`, campos opcionales de puerto en `Parameter` y `apiClient.getPortTelemetry(..., signal?)`.
- **`web/src/hooks/usePortTelemetryHover.ts`**: debounce `250 ms`, gracia de cierre `150 ms`, caché TTL `2 s` invalidada por `cacheVersion`, `AbortController` en salida/desmontaje y cierre con `Escape`.
- **`web/src/components/PortSignalTooltip.tsx` + `web/src/styles.css`**: popover `position: fixed` con clamping al viewport, etiqueta efectiva/fija, presencia, conector (`DB9` / `BNC` / `OPT`), ruta trazada, `SignalEssence`, métricas SNMP/driver agrupadas con badge `via <sourceDeviceId>`, alarmas activas y botón *Pin in Inspector*.
- **Integración UI**: `App.tsx` (invalida caché en eventos SignalR), `TopologyView.tsx` (puertos E/S, desactivado en `kioskMode`/drag/menú contextual, *Pin in Inspector* ejecuta *Signal Probe*) y `RouterMatrixPanel.tsx` (cabeceras de entrada/salida, cero HTTP en celdas).
- **Tests**: creado `PortSignalTooltip.test.tsx` (3 tests con fake timers) y ampliado `RouterMatrixPanel.test.tsx` (hover en cabecera mostrando `-4.2 dBm` heredado).

## Verificación
- `npm test --prefix web`: **8/8 suites, 23/23 tests superados**.
- `npm run build --prefix web`: **exit 0**, `index-D7lmr9aR.js` = `90.29 kB`, 0 warnings > 500 kB.
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: **249/249 superadas** (sin cambios backend en SIG-3).
- Auditoría `AGENTS.md`: `OIDs=0 ApiSockets=0`.

## Siguiente Paso
- Hacer commit de **SIG-3** y reiniciar `.\run.ps1 -Stop` / `.\run.ps1` para probar **SIG-1..SIG-3** en vivo.
