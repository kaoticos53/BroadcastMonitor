# Sesión 2026-12-22 — Fase A1: Motor de Reglas y Auto-Failover (`Trigger → Action`)

## Objetivo
Implementar `.ai/specs/mcr-phase1-rules-auto-failover.md` siguiendo SDD + TDD (Red → Green → Refactor) sin tocar `Transports`, `Protocols` ni `Drivers`.

## Cambios Clave
- **`Broadcast.Core`**: creado `src/Broadcast.Core/Automation.cs` (`AutomationTriggerKind`, `AutomationComparisonOperator`, `AutomationActionKind`, `AutomationActionSpec`, `AutomationRule`, `AutomationActionResult`, `AutomationExecutionRecord`, `AutomationRuleRuntimeState`, `AutomationEvaluationOutcome`, `AutomationRuleEvaluator`).
- **`Broadcast.Contracts`**: creados `Persistence/IAutomationRuleRepository.cs`, `IAutomationEngine.cs` y `Events/AutomationRuleTriggeredEvent.cs`.
- **`Broadcast.Infrastructure`**: creados `Persistence/AutomationRuleEntity.cs`, `Persistence/AutomationExecutionEntity.cs`, `Persistence/SqliteAutomationRuleRepository.cs` y `Automation/AutomationEngineService.cs`; actualizado `AppDbContext.cs` con `AutomationRules` y `AutomationExecutions` (`DateTimeOffsetToBinaryConverter`).
- **`Broadcast.Api`**: creado `Endpoints/AutomationEndpoints.cs` (`GET/POST/PUT/DELETE /api/automation/rules`, `POST .../test`, `GET /api/automation/executions`); actualizado `MonitoringHub.cs`, `EventBusBridgeService.cs`, `ApiDtos.cs` y `Program.cs` (DI + `CREATE TABLE IF NOT EXISTS`).
- **`web/`**: creados/actualizados `types/broadcast.ts`, `services/apiClient.ts`, `hooks/useMonitoringHub.ts`, `components/AutomationRulesPanel.tsx`, `App.tsx` (pestaña **Automation**) y `styles.css`.
- **`tests/Broadcast.Tests`**: creado `AutomationRulesTests.cs` (evaluador puro, operadores, SQLite in-memory, `AutomationEngineService` con `ManualTimeProvider`, API + SignalR + RBAC + *dry-run* + `AuditLogs`).

## Decisiones
- Suscripción síncrona a `eventBus.SubscribeAllAsync` en `StartAsync` para no perder eventos iniciales.
- `ManualTimeProvider` local en el test para validar `HoldOffSeconds` y `CooldownSeconds` de forma determinista.
- Se usó `-c Release` porque una instancia externa de `Broadcast.Api` bloqueaba `bin/Debug`.

## Verificación
- TDD **Red**: `dotnet test -c Release --filter "AutomationRulesTests"` → exit `1` (tipos/namespace ausentes).
- `dotnet build -c Release BroadcastMonitor.sln`: **0 advertencias, 0 errores**.
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: **199/199 superadas, 0 fallidas, 0 omitidas**.
- `npm run build --prefix web`: **exit 0**.
- Auditoría `AGENTS.md`: `OIDs=0 ApiSockets=0`.

## Siguiente Paso
Hacer commit de **Fase A1** o continuar con **A2** (`mcr-phase2-tieline-multirouter.md`) / **D1** (`qual-phase1-frontend-vitest-suite.md`).
