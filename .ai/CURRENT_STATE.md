# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-22
- **Rama / HEAD base**: `master` (sobre `0bc4667` — **Roadmap Videohub VH-1..VH-3** y planes `evolution-roadmap.md` commiteados; **Fase A1** completa pendiente de commit)
- **Estado general**: Las **6 fases** base, **Signal Flow Topology**, las **4 fases de Broadcast Studio Lab**, el **Roadmap Videohub (VH-1..VH-3)** y la **Fase A1** (**Motor de Reglas y Auto-Failover** `Trigger → Action` con histéresis en SQLite) están **completos y verificados**.

## Última Verificación Conocida
- `dotnet build -c Release BroadcastMonitor.sln`: **0 advertencias, 0 errores** (9 proyectos). *Nota: `bin/Debug` bloqueado por instancia externa de `Broadcast.Api`.*
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: **199/199 superadas** (0 fallidas, 0 omitidas).
- `npm run build --prefix web`: **exit 0** (`tsc -b && vite build`).
- Auditoría `AGENTS.md`: **0** OIDs SNMP literales (`1.3.6.1`) en `src/`, **0** sockets/`ITransport` en `src/Broadcast.Api`.

## Capacidades Implementadas
- **A1 (Automation & Auto-Failover)**:
  - `Broadcast.Core/Automation.cs`: `AutomationTriggerKind`, `AutomationComparisonOperator`, `AutomationActionKind`, `AutomationRule`, `AutomationExecutionRecord`, `AutomationRuleEvaluator` puro (`HoldOffSeconds`, `CooldownSeconds`, anti-rebote).
  - `Broadcast.Contracts`: `IAutomationRuleRepository`, `IAutomationEngine`, `AutomationRuleTriggeredEvent`.
  - `Broadcast.Infrastructure`: `AutomationRuleEntity`, `AutomationExecutionEntity`, `SqliteAutomationRuleRepository`, `AutomationEngineService` (`IHostedService`, `TimeProvider` inyectable, acciones `ExecuteSalvo`/`RouteCrosspoint`/`SendTally`/`LockOutput` + auditoría).
  - `Broadcast.Api`: `/api/automation/{rules,executions}`, `POST .../test` (`dryRun`), RBAC (`Viewer` lee, `Admin` gestiona/prueba), SignalR `AutomationRuleTriggered`, `AuditLogs`.
  - `web/`: pestaña **Automation** (`AutomationRulesPanel.tsx`) con constructor visual, toggle Enable/Disable, *Dry-Run*, *Run Now* e historial en vivo.
- **Stack previo**: Videohub v2.8 completo + Setup UI + Signal Flow agrupado/bancos, SW-P-08, TSL UMD v3.1/v5.0, AMWA NMOS IS-04/05, SNMP declarativo, `Virtual Studio`, `Signal Probe`, `Studio Lab`, 21 fichas de catálogo y 5 perfiles SNMP.

## Próximos Pasos Candidatos
1. Hacer commit de **Fase A1** (`mcr-phase1-rules-auto-failover`).
2. Continuar con la siguiente fase elegida en `.ai/specs/evolution-roadmap.md` (p. ej. **A2 Tie-Lines**, **D1 Vitest** o **D2 Code-Splitting**).
