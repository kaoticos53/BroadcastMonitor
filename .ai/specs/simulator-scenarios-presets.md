# Spec: Fase 2 — Escenarios Multi-Equipo y Presets Rápidos (`--scenario` / `--preset`)

- **Slug**: `simulator-scenarios-presets`
- **Estado**: `done`
- **Fecha**: `2026-12-20`

## 1. Objetivo y No-Objetivos
- **Objetivo**: Permitir arrancar un estudio completo con múltiples simuladores simultáneos mediante `--scenario simulators/studio-a.json` y ofrecer presets rápidos integrados (`--preset videohub-40x40 | swp08-32x32 | tsl-v5-multiviewer`) en `tools/Broadcast.Simulators`.
- **No-objetivos**: Inyección de fallos/latencia (Fase 3) y Docker Compose de simuladores (Fase 4).

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `src/*` | Ninguno. | N/A |
| `tools/Broadcast.Simulators` | `Profiles/SimulatorPresetCatalog.cs`, `Profiles/SimulatorScenarioModels.cs`, `Profiles/SimulatorScenarioLoader.cs`, `SimulatorHostManager.cs`, flags `--preset` y `--scenario` en `Program.cs`. | Sí (solo `Broadcast.Protocols`) |
| `simulators/` | `studio-a.json`. | N/A |
| `tests/Broadcast.Tests` | `SimulatorScenariosTests.cs`. | Sí |

## 3. Contratos, DTOs o Esquema Declarativo
- `SimulatorScenario`: `id`, `name`, `devices: [{ id, protocol?, port?, profilePath?, preset? }]`.
- Presets: `videohub-40x40`, `swp08-32x32`, `tsl-v5-multiviewer`.
- Confirmación de reglas: sin `IDevice` monolítica, sin OIDs SNMP literales en `.cs`, sin sockets en `Broadcast.Api`.

## 4. Plan TDD (Red → Green → Refactor)
- [x] **Red**: `SimulatorScenariosTests` (`SimulatorPresetCatalog_ResolvesBuiltInPresets`, `SimulatorScenarioLoader_LoadsAndValidates_MultiDeviceScenario`, `SimulatorHostManager_RunsMultiDeviceScenario_AndDriversConnectSimultaneously`).
- [x] **Green**: Implementar catálogo de presets, cargador de escenarios, `SimulatorHostManager`, `studio-a.json` y CLI `--preset`/`--scenario`.
- [x] **Refactor**: 0 warnings, verificar `dotnet build` y `dotnet test`.

## 5. Criterios de Aceptación
- [x] `--preset` resuelve los presets integrados sin necesidad de indicar rutas JSON.
- [x] `SimulatorHostManager` levanta y detiene múltiples simuladores simultáneos y los 3 drivers reales operan en paralelo contra ellos.
- [x] `dotnet build` y `dotnet test` terminan con código 0.
