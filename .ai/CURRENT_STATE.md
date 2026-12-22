# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-22
- **Rama / HEAD base**: `master` (sobre `084b931` — **Fases A1 y A2** commiteadas; **Fase A3** completa pendiente de commit)
- **Estado general**: El **Track A completo (A1 Auto-Failover, A2 Tie-Lines, A3 Snapshots & Drift)**, el **Roadmap Videohub (VH-1..VH-3)**, **Broadcast Studio Lab (1–4)** y **Signal Flow Topology** están **completos y verificados**.

## Última Verificación Conocida
- `dotnet build -c Release BroadcastMonitor.sln`: **0 advertencias, 0 errores** (9 proyectos). *Nota: `bin/Debug` bloqueado por instancia externa de `Broadcast.Api`.*
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: **206/206 superadas** (0 fallidas, 0 omitidas).
- `npm run build --prefix web`: **exit 0** (`tsc -b && vite build`).
- Auditoría `AGENTS.md`: **0** OIDs SNMP literales (`1.3.6.1`) en `src/`, **0** sockets/`ITransport` en `src/Broadcast.Api`.

## Capacidades Implementadas
- **A3 (Router Snapshots, Drift & Selective Restore)**:
  - `Broadcast.Core/RouterSnapshots.cs`: `RouterRestoreScope` (`[Flags]`), `RouterSnapshot`, `RouterDiffItem`, `RouterSnapshotDiff`, `RouterRestoreResult` y comparador puro `RouterSnapshotDiffCalculator`.
  - `Broadcast.Contracts`: `IRouterSnapshotRepository`, `IRouterSnapshotService`.
  - `Broadcast.Infrastructure`: `RouterSnapshotEntity`, `SqliteRouterSnapshotRepository`, `RouterSnapshotService` (orden seguro: `Labels` → `TakeMode` → `SerialDirections` → `Crosspoints` → `Locks`).
  - `Broadcast.Api`: `RouterSnapshotEndpoints` (`/api/devices/{id}/snapshots`, `/diff`, `/restore`, RBAC `Viewer`/`Admin`, `AuditLogs`: `ROUTER_SNAPSHOT_{CAPTURE,RESTORE,DELETE}`).
  - `web/`: 5ª sub-pestaña **Snapshots & Drift** en `VideohubSetupPanel.tsx` con captura, diff visual y checkboxes de restauración selectiva.
- **Stack previo**: A1 (Automation Rules), A2 (Tie-Line Routing), VH-1..VH-3 (Videohub v2.8 + Setup UI + Signal Flow agrupado/bancos), SW-P-08, TSL UMD v3.1/v5.0, AMWA NMOS IS-04/05, SNMP declarativo, `Virtual Studio`, `Signal Probe`, `Studio Lab`, 21 fichas de catálogo y 5 perfiles SNMP.

## Próximos Pasos Candidatos
1. Hacer commit de **Fase A3** (`mcr-phase3-router-snapshots-diff`).
2. Continuar con **Track B** (B3 Alerting/Correlación, B1 HyperDeck tras spec oficial) o **Track D** (**D1 Vitest** / **D2 Code-Splitting**) en `.ai/specs/evolution-roadmap.md`.
