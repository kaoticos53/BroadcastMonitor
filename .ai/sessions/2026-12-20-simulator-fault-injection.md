# Sesión 2026-12-20 — Fase 3: Simulación de Fallos, Latencia y Fragmentación TCP

- **Objetivo**: Añadir `FaultInjectionOptions` y `FaultInjector` en `tools/Broadcast.Simulators` para probar latencia, jitter, fragmentación TCP extrema, `NAK` deterministas/probabilísticos y pérdida de señal SDI (`[F]` / `[L]`).
- **Spec**: `.ai/specs/simulator-fault-injection.md` (`done`).

## Cambios Clave
- `tools/Broadcast.Simulators/Profiles/FaultInjectionOptions.cs`, `SimulatorProfileModels.cs` (`Faults`), `SimulatorProfileLoader.cs` (`ValidateFaultOptions`).
- `tools/Broadcast.Simulators/FaultInjector.cs`: `ToggleHighLatency`, `ApplyResponseDelayAsync`, `ShouldInjectNak`, `WritePayloadAsync`.
- `VideohubTcpSimulator.cs`: `Faults`, `ToggleInputSignalLossAsync`, `SetInputStatusAsync`, inyección en `ProcessClientMessageAsync` y `ClientSession.SendAsync` (no inyecta `NAK` en `PING`).
- `Swp08TcpSimulator.cs`: `Faults`, inyección en `ProcessClientMessageAsync` y `ClientSession.SendAsync`.
- `TslUmdSimulator.cs`: `Faults`, inyección en `SendUpdateAsync` y `TcpSession.SendAsync`.
- `SimulatorHostManager.cs` y `Program.cs`: propaga `profile.Faults` y añade teclas `[F]` (SDI loss) y `[L]` (+400 ms latencia).
- `simulators/bmd-videohub-chaos.json` y `tests/Broadcast.Tests/SimulatorFaultInjectionTests.cs` (4 tests nuevos).

## Verificación
- `dotnet build BroadcastMonitor.sln`: **0 advertencias, 0 errores**.
- `dotnet test BroadcastMonitor.sln --no-build`: **100/100 superadas** (0 fallidas, 0 omitidas, 4 s).

## Siguiente Paso
- Hacer commit de la Fase 3 y continuar con la Fase 4 (Docker Compose + `README.md`) si el usuario confirma.
