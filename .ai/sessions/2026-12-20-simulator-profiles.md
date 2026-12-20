# Sesión 2026-12-20 — Fase 1: Perfiles de Hardware en JSON para Simuladores

- **Objetivo**: Implementar perfiles JSON declarativos por modelo de hardware en `simulators/` (`--profile`) para `VideohubTcpSimulator`, `Swp08TcpSimulator` y `TslUmdSimulator`.
- **Spec**: `.ai/specs/simulator-hardware-profiles.md` (`done`).

## Cambios Clave
- `tools/Broadcast.Simulators/Profiles/SimulatorProfileModels.cs` y `SimulatorProfileLoader.cs`: esquema y validación estricta.
- `VideohubTcpSimulator.cs`: soporte de `ModelName`, `MonitoringOutputs`, `SerialPorts`, `InputLabels`, `OutputLabels`, `LockedOutputs` y `InputStatuses` (`VIDEO INPUT STATUS:`).
- `Swp08TcpSimulator.cs`: soporte de `Matrices`, `Levels` y `ProtectedDestinations` (`NAK`).
- `TslUmdSimulator.cs`: soporte de `InitialDisplays` (enviados al conectar en TCP) y `AutoCycleMs`.
- `Program.cs` & `.csproj`: flag `--profile <ruta.json>` y copia de `simulators/*.json`.
- `simulators/`: `bmd-videohub-40x40.json`, `probel-sirius-32x32.json`, `tsl-multiviewer-v5.json`.
- `tests/Broadcast.Tests/SimulatorProfilesTests.cs`: 4 tests nuevos.

## Verificación
- `dotnet build BroadcastMonitor.sln`: **0 advertencias, 0 errores**.
- `dotnet test BroadcastMonitor.sln --no-build`: **93/93 superadas** (0 fallidas, 0 omitidas, 4 s).

## Siguiente Paso
- Hacer commit de la Fase 1 y continuar con la Fase 2 (escenarios multi-equipo y presets) si el usuario confirma.
