# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-22
- **Rama / HEAD base**: `master` (sobre `1bbd7ea` — **Fase A1** commiteada; **Fase A2** completa pendiente de commit)
- **Estado general**: Las **6 fases** base, **Signal Flow Topology**, las **4 fases de Broadcast Studio Lab**, el **Roadmap Videohub (VH-1..VH-3)**, **Fase A1** (*Automation & Auto-Failover*) y **Fase A2** (*Multi-Router Tie-Line Routing*) están **completos y verificados**.

## Última Verificación Conocida
- `dotnet build -c Release BroadcastMonitor.sln`: **0 advertencias, 0 errores** (9 proyectos). *Nota: `bin/Debug` bloqueado por instancia externa de `Broadcast.Api`.*
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: **202/202 superadas** (0 fallidas, 0 omitidas).
- `npm run build --prefix web`: **exit 0** (`tsc -b && vite build`).
- Auditoría `AGENTS.md`: **0** OIDs SNMP literales (`1.3.6.1`) en `src/`, **0** sockets/`ITransport` en `src/Broadcast.Api`.

## Capacidades Implementadas
- **A2 (Tie-Line Multi-Router Routing)**:
  - `Broadcast.Core/TieLineRouting.cs`: `TieLineRouteRequest`, `TieLineHopCommand`, `TieLineRoutePlan`, `TieLineExecutionResult` y `TieLinePathResolver` (BFS determinista, evita puertos bloqueados y ciclos).
  - `Broadcast.Contracts/ITieLineRoutingService.cs` + `Broadcast.Infrastructure/Routing/TieLineRoutingService.cs` (ejecución multi-salto sobre `IRouterControl` con *rollback best-effort*).
  - `Broadcast.Api/Endpoints/TieLineRoutingEndpoints.cs`: `POST /api/routing/tieline/plan` (`Viewer`) y `POST /api/routing/tieline/execute` (`Operator`, `AuditLogs`: `TIELINE_ROUTE_EXECUTE`, `409 Conflict` en bloqueo/fallo).
  - `web/src/components/TieLineRouterPanel.tsx`: selector Source/Dest Router+Port, *Plan Route* con vista previa de saltos y *Execute Multi-Hop Take*.
- **Stack previo**: A1 (Automation Rules), VH-1..VH-3 (Videohub v2.8 + Setup UI + Signal Flow agrupado/bancos), SW-P-08, TSL UMD v3.1/v5.0, AMWA NMOS IS-04/05, SNMP declarativo, `Virtual Studio`, `Signal Probe`, `Studio Lab`, 21 fichas de catálogo y 5 perfiles SNMP.

## Próximos Pasos Candidatos
1. Hacer commit de **Fase A2** (`mcr-phase2-tieline-multirouter`).
2. Continuar con la siguiente fase de `.ai/specs/evolution-roadmap.md` (p. ej. **A3 Snapshots & Drift**, **D1 Vitest** o **D2 Code-Splitting**).
