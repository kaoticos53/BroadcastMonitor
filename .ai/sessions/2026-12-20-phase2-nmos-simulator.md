# Sesión 2026-12-20 — Commit Fase 1 y Fase 2 (`NmosHttpSimulator`)

## Objetivo
Hacer commit de la Fase 1 (`1cf8d4b`) e implementar la Fase 2: simulador ligero AMWA NMOS (IS-04 v1.3 + IS-05 v1.1) sobre `TcpListener`, perfil/preset/escenario, puerto `8010` en Docker Compose y tests de integración E2E.

## Cambios clave
- **Git**: Fase 1 confirmada en `master` (`1cf8d4b`).
- **Spec SDD**: `.ai/specs/phase2-nmos-simulator.md` (`done`).
- **`tools/Broadcast.Simulators`**:
  - `NmosHttpSimulator.cs`: servidor HTTP/1.1 sobre `TcpListener` (puerto `8010`, reutiliza `_resolvedPort` al reiniciar, `Connection: close`, `manifest_href` y `sr-ctrl` dinámicos desde `Host`, `AddDynamicSender`, `FaultInjector`).
  - `Profiles/SimulatorProfileModels.cs`, `SimulatorProfileLoader.cs`, `SimulatorPresetCatalog.cs` (`nmos-st2110`).
  - `SimulatorHostManager.cs`, `Program.cs` (`--protocol nmos`, hotkey `[A]`), `Dockerfile` (`EXPOSE 8010`).
- **Configuración y docs**: `simulators/nmos-studio-ip.json`, `simulators/studio-a.json` (4 dispositivos), `docker-compose.yml` (`8010:8010`), `README.md`.
- **Tests**: `tests/Broadcast.Tests/NmosSimulatorIntegrationTests.cs` (2 tests E2E) y actualización de `SimulatorScenariosTests.cs`.

## Decisiones
- Se usa `TcpListener` en lugar de `HttpListener` para evitar permisos ACL en Windows (`0.0.0.0`) y soportar puerto efímero `0` en tests (registrado como **ADR-16**).
- **0 cambios** en `src/`.

## Verificación
- **TDD Red**: `dotnet test --filter "FullyQualifiedName~NmosSimulatorIntegrationTests"` falló por ausencia esperada de `NmosHttpSimulator`.
- **Build .NET**: `dotnet build BroadcastMonitor.sln` → **0 advertencias, 0 errores**.
- **Tests .NET**: `dotnet test BroadcastMonitor.sln --no-build` → **118 superadas, 0 fallidas, 0 omitidas** (4 s).
- **Dependencias**: `Broadcast.Simulators.csproj` solo referencia `Broadcast.Protocols.csproj`.

## Siguiente paso
Confirmar commit de la Fase 2 y continuar con **Fase 3** (`IRouterLockControl` + *Salvos* MCR) o **Fase 6** (CI GitHub Actions).
