# Spec: Fase A1 — Motor de Reglas y Auto-Failover (`Trigger → Action`)

- **Slug**: `mcr-phase1-rules-auto-failover`
- **Estado**: `draft`
- **Fecha**: `2026-12-22`
- **Roadmap**: [evolution-roadmap.md](evolution-roadmap.md)

## 1. Objetivo y No-Objetivos
- **Objetivo**: Implementar un motor declarativo de reglas `Trigger → Action` persistido en SQLite (`AutomationRules`, `AutomationExecutions`) con histéresis (`HoldOffSeconds`) y enfriamiento (`CooldownSeconds`) para automatizar *failover* N+1 (p. ej.: si `RX-1` entra en `SIGNAL_LOS` o `CONNECTION_LOST` durante > 3 s → ejecutar Salvo `Backup TX` y enviar UMD `Amber`).
- **No-objetivos**: No incluye lenguaje de scripting arbitrario (ni Lua/JS/C# dinámico), ni programación horaria tipo cron (solo reactivo a eventos de dominio en `IEventBus`).

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | `AutomationTriggerKind` (`AlarmActive`, `ConnectionLost`, `SignalLos`, `ParameterThreshold`), `AutomationActionKind` (`ExecuteSalvo`, `RouteCrosspoint`, `SendTally`, `LockOutput`), `AutomationRule`, `AutomationExecutionRecord` y evaluador puro `AutomationRuleEvaluator`. | Sí (cero dependencias externas) |
| `Broadcast.Contracts` | `IAutomationRuleRepository` (`GetAllAsync`, `GetByIdAsync`, `UpsertAsync`, `DeleteAsync`, `AppendExecutionAsync`, `QueryExecutionsAsync`) y `AutomationRuleTriggeredEvent` (`IDomainEvent`). | Sí (solo `Broadcast.Core`) |
| `Broadcast.Transports` | Ninguno. | N/A |
| `Broadcast.Protocols` | Ninguno. | N/A |
| `Broadcast.Drivers` | Ninguno. | N/A |
| `Broadcast.Infrastructure` | `AutomationRuleEntity`, `AutomationExecutionEntity`, `SqliteAutomationRuleRepository` y `AutomationEngineService` (`BackgroundService` suscrito síncronamente a `IEventBus` en `StartAsync`, usando `TimeProvider` inyectable). | Sí |
| `Broadcast.Api` | Endpoints `GET/POST/PUT/DELETE /api/automation/rules`, `POST /api/automation/rules/{id}/test` (`Admin`), `GET /api/automation/executions` (`Viewer`), evento SignalR `AutomationRuleTriggered`, `AuditLogs` (`AUTOMATION_RULE_UPSERT`, `AUTOMATION_RULE_DELETE`, `AUTOMATION_RULE_TRIGGERED`), `CREATE TABLE IF NOT EXISTS` en `Program.cs`. | Sí (cero sockets / `ITransport`) |
| `profiles/` | Ninguno. | N/A |
| `web/` | Nuevo `AutomationRulesPanel.tsx` (constructor visual de regla, toggle Enable/Disable, *Dry-Run* y tabla de ejecuciones), integrado en `App.tsx`, `apiClient.ts`, `useMonitoringHub.ts` y `types/broadcast.ts`. | Sí |

## 3. Contratos, DTOs o Esquema Declarativo
- **`AutomationRule` (`Broadcast.Core`)**:
  - `Id`, `Name`, `Enabled`, `SourceDeviceId`, `TriggerKind`, `AlarmCode?`, `ParameterId?`, `ComparisonOperator?` (`Gt`/`Gte`/`Lt`/`Lte`/`Eq`), `ThresholdValue?`, `PortIndex?`, `HoldOffSeconds` (`≥ 0`), `CooldownSeconds` (`≥ 0`), `Actions` (`IReadOnlyList<AutomationActionSpec>`), `UpdatedAt`.
- **Endpoints HTTP (`Broadcast.Api`)**:
  - `GET /api/automation/rules` (`Viewer`)
  - `POST /api/automation/rules` / `PUT /api/automation/rules/{id}` / `DELETE /api/automation/rules/{id}` (`Admin`)
  - `POST /api/automation/rules/{id}/test` (`Admin`, ejecuta *dry-run* sin alterar equipos si `dryRun=true`)
  - `GET /api/automation/executions?ruleId=&limit=100` (`Viewer`)
- **SignalR**: `AutomationRuleTriggered` (`AutomationRuleTriggeredEvent`).
- **Confirmación de reglas**: sin `IDevice` monolítica, sin OIDs SNMP literales en `.cs`, sin sockets en `Broadcast.Api`.

## 4. Plan TDD (Red → Green → Refactor)
- [ ] **Red**:
  - `AutomationRuleEvaluatorTests` (puro): valida `AlarmActive`, `ConnectionLost`, `SignalLos`, `ParameterThreshold`, *hold-off* (no dispara antes de N s), cancelación si se limpia antes de expirar y *cooldown* (anti-rebote).
  - `SqliteAutomationRuleRepositoryTests` (SQLite in-memory): CRUD de reglas e historial de ejecuciones.
  - `AutomationEngineServiceTests` (con `FakeTimeProvider` + `InMemoryEventBus` + fakes ISP): simula `SIGNAL_LOS` durante 4 s → dispara `ExecuteSalvo` + `SendTally(Amber)` y publica `AutomationRuleTriggeredEvent`.
  - `AutomationApiIntegrationTests`: CRUD, *dry-run*, RBAC (`Viewer` lee, solo `Admin` edita/prueba), `AuditLogs` y recepción SignalR.
- [ ] **Green**: implementar `Core` → `Contracts` → `Infrastructure` → `Api` → `web/`.
- [ ] **Refactor**: 0 warnings; ejecutar `dotnet build`, `dotnet test` y `npm run build --prefix web`.

## 5. Criterios de Aceptación
- [ ] Una regla `SIGNAL_LOS` / `CONNECTION_LOST` respeta `HoldOffSeconds` y `CooldownSeconds` sin disparos espurios.
- [ ] Las ejecuciones se persisten en SQLite, se auditan en `AuditLogs` y se notifican en vivo vía SignalR.
- [ ] `AutomationRulesPanel` permite crear, activar/desactivar, probar en *dry-run* y revisar el historial respetando RBAC.
- [ ] `dotnet build`, `dotnet test` y `npm run build --prefix web` terminan con código 0.
