# Sesión 2026-12-20 — Fase 2: Escenarios Multi-Equipo y Presets Rápidos

- **Objetivo**: Implementar catálogo de presets integrados (`--preset`), cargador de escenarios multi-equipo (`--scenario`) y `SimulatorHostManager`.
- **Spec**: `.ai/specs/simulator-scenarios-presets.md` (`done`).

## Cambios Clave
- `tools/Broadcast.Simulators/Profiles/SimulatorPresetCatalog.cs`: presets `videohub-40x40`, `swp08-32x32`, `tsl-v5-multiviewer`.
- `tools/Broadcast.Simulators/Profiles/SimulatorScenarioModels.cs` y `SimulatorScenarioLoader.cs`: validación de IDs/puertos únicos y path traversal.
- `tools/Broadcast.Simulators/SimulatorHostManager.cs`: orquesta múltiples simuladores (`StartAllAsync`, `DropAllAsync`).
- `tools/Broadcast.Simulators/Program.cs`: flags `--preset` y `--scenario`.
- `tools/Broadcast.Simulators/VideohubTcpSimulator.cs`: envía `VIDEO OUTPUT ROUTING:` + `ACK` combinados al solicitante y difunde a los demás clientes.
- `simulators/studio-a.json` y `tests/Broadcast.Tests/SimulatorScenariosTests.cs` (3 tests nuevos).

## Verificación
- `dotnet build BroadcastMonitor.sln`: **0 advertencias, 0 errores**.
- `dotnet test BroadcastMonitor.sln --no-build`: **96/96 superadas** (0 fallidas, 0 omitidas, 2 s).

## Siguiente Paso
- Hacer commit de la Fase 2 y continuar con la Fase 3 (resiliencia/fallos) si el usuario confirma.
