# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-23
- **Rama / HEAD base**: `master` (`aa2c48f` — **A1–A3, B1–B3, C1–C2, D1** commiteadas; **Fase D2 Code-Splitting Web** completa y verificada, pendiente de commit)
- **Estado general**: **10 de 10 fases** del roadmap de evolución (**A1–A3, B1–B3, C1–C2, D1–D2**), **VH-1..VH-3**, **Studio Lab (1–4)** y **Signal Flow Topology** están **completos y verificados**.

## Última Verificación Conocida
- Backend .NET (desde C1, sin cambios en C2/D1/D2): `dotnet build -c Release` **0W/0E**, `dotnet test -c Release --no-build` **234/234 superadas**.
- `npm test --prefix web`: **6/6 suites, 13/13 tests superados** (0 fallidos, 0 omitidos).
- `npm run build --prefix web`: **exit 0**, **0 warnings de chunk > 500 kB** (`index-SlZrHnIC.js` = `76.37 kB` / gzip `19.75 kB`; mayor chunk `vendor-recharts` = `428.25 kB`).
- Auditoría `AGENTS.md`: **0** cambios en `src/`, **0** OIDs SNMP literales, **0** sockets en `Broadcast.Api`.

## Capacidades Implementadas Recientemente
- **D2 (Code-Splitting y Optimización de Bundle `web/`)**:
  - `web/vite.config.ts`: `manualChunks` (`vendor-react`, `vendor-xyflow`, `vendor-recharts`, `vendor-signalr`) con normalización cross-platform de separadores.
  - `web/src/App.tsx`: `React.lazy` + `<Suspense>` en `TopologyView`, `VirtualStudioView`, `McrWallView`, `AuditLogPanel`, `AutomationRulesPanel`, `NotificationsPanel`, `DeviceDetailPanel`, `VideohubSetupPanel`, `MediaRecorderPanel` y carga condicional de `StudioLabDrawer`.
  - Reducción del chunk principal: `1,171.81 kB` → **`76.37 kB` (-93.5 %)**.
- **Stack completo**: D1 (Vitest + CI), C1–C2 (MCR Wall/SLA + Context Menu), B1–B3 (HyperDeck + SNMPv2c Traps/Ember+ + Notificaciones/Correlación), A1–A3 (Auto-Failover + Tie-Lines + Snapshots/Drift), VH-1..VH-3, SW-P-08, TSL UMD v3.1/v5.0, AMWA NMOS IS-04/05, `Virtual Studio`, `Signal Probe`, `Studio Lab`, 22 fichas de catálogo y 5 perfiles SNMP.

## Próximos Pasos Candidatos
1. Hacer commit atómico de **Fase D2** (`qual-phase2-web-code-splitting-perf`) para cerrar el roadmap de evolución en `master`.
2. Definir nuevas prioridades (p. ej. E2E con Playwright, control de escritura Ember+ completo o `git push`/release).
