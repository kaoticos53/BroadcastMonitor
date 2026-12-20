# Sesión 2026-12-20 — Commit Fase 2 y Fase 3 (`IRouterLockControl` + *Salvos* MCR)

## Objetivo
Hacer commit de la Fase 2 (`9cfb5d6`) e implementar la Fase 3: capacidad segregada `IRouterLockControl` (Lock/Unlock), *salvos* multi-crosspoint persistidos en SQLite, endpoints HTTP y controles en `web/`.

## Cambios clave
- **Git**: Fase 2 confirmada en `master` (`9cfb5d6`).
- **Spec SDD**: `.ai/specs/phase3-mcr-lock-and-salvos.md` (`done`).
- **`Broadcast.Core` / `Broadcast.Contracts`**: `RoutingSalvo.cs`, `IRouterLockControl.cs`, `Persistence/ISalvoRepository.cs`.
- **`Broadcast.Drivers`**: `VideohubDriver` (`O`/`U`/`F`) y `SimulatedRouterDriver` implementan `IRouterLockControl` (`Swp08Driver` y `NmosRouterDriver` no).
- **`Broadcast.Infrastructure`**: `InMemoryDeviceRegistry` resuelve `"RouterLockControl"`; `SalvoEntity`, `AppDbContext.Salvos`, `SqliteSalvoRepository`.
- **`Broadcast.Api`**: DI `ISalvoRepository` + `CREATE TABLE IF NOT EXISTS "Salvos"` en `Program.cs`; `SetOutputLockRequest`, `UpsertSalvoRequest`; endpoints `outputs/{idx}/lock|unlock` y CRUD+`execute` en `/api/salvos`.
- **`web/`**: `RouterMatrixPanel.tsx` (toggles Lock/Unlock condicionales por `RouterLockControl`), `SalvoPanel.tsx`, `App.tsx`, `apiClient.ts`, `types/broadcast.ts`, `styles.css`.
- **Tests**: `McrLockAndSalvosTests.cs` (4 tests) y `ApiIntegrationTests.cs` actualizado con `"RouterLockControl"`.

## Decisiones
- Mantenido ISP estricto: `IRouterLockControl` separada de `IRouterControl`.
- Ejecución de *salvos* tolera fallos parciales (ej. salida bloqueada) reportando `SucceededCount`/`FailedCount` y error por entrada.
- Registrado **ADR-17** en `.ai/MEMORY.md`.

## Verificación
- **TDD Red**: `dotnet test --filter "FullyQualifiedName~McrLockAndSalvosTests"` falló como se esperaba antes de implementar.
- **Build .NET**: `dotnet build BroadcastMonitor.sln` → **0 advertencias, 0 errores**.
- **Tests .NET**: `dotnet test BroadcastMonitor.sln --no-build` → **122 superadas, 0 fallidas, 0 omitidas** (4 s).
- **Build Web**: `npm run build --prefix web` → **exit 0** (`tsc -b && vite build`).
- **Auditoría**: 0 referencias a `VideohubDriver`/`ITransport`/`Socket` en `Broadcast.Api`.

## Siguiente paso
Confirmar commit de la Fase 3 y continuar con **Fase 4** (NMOS WebSocket IS-04 + disconnect) o **Fase 6** (CI GitHub Actions).
