# Spec: Fase 3 — Simulación de Fallos, Latencia y Fragmentación TCP (Chaos / QA)

- **Slug**: `simulator-fault-injection`
- **Estado**: `done`
- **Fecha**: `2026-12-20`

## 1. Objetivo y No-Objetivos
- **Objetivo**: Añadir inyección configurable de latencia, *jitter*, fragmentación TCP extrema y `NAK` deterministas/probabilísticos (`FaultInjectionOptions` / `FaultInjector`) en los 3 simuladores, más atajos interactivos en consola para pérdida de señal SDI (`[F]`) y latencia alta (`[L]`).
- **No-objetivos**: No incluye cambios en `src/` ni contenedorización Docker Compose de simuladores (Fase 4).

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `src/*` | Ninguno. | N/A |
| `tools/Broadcast.Simulators` | `Profiles/FaultInjectionOptions.cs`, `FaultInjector.cs`, soporte en `SimulatorProfileModels`, `SimulatorProfileLoader`, `VideohubTcpSimulator`, `Swp08TcpSimulator`, `TslUmdSimulator`, `SimulatorHostManager`, teclas `[F]` y `[L]` en `Program.cs`. | Sí (solo `Broadcast.Protocols`) |
| `simulators/` | `bmd-videohub-chaos.json`. | N/A |
| `tests/Broadcast.Tests` | `SimulatorFaultInjectionTests.cs`. | Sí |

## 3. Contratos, DTOs o Esquema Declarativo
- `FaultInjectionOptions`: `responseDelayMs`, `jitterMs`, `fragmentWriteSize`, `fragmentDelayMs`, `nakEveryNCommands`, `nakProbability`.
- Integrado en `SimulatorProfile.Faults` (opcional).
- Confirmación de reglas: sin `IDevice` monolítica, sin OIDs SNMP literales en `.cs`, sin sockets en `Broadcast.Api`.

## 4. Plan TDD (Red → Green → Refactor)
- [x] **Red**: `SimulatorFaultInjectionTests` (validación de opciones, Videohub fragmentado + latencia + `NAK` + `ToggleInputSignalLossAsync`, SW-P-08 fragmentado + `NAK`, TSL UMD TCP v5.0 `DLE/STX` fragmentado).
- [x] **Green**: Implementar `FaultInjectionOptions`, `FaultInjector` e integrarlos en simuladores, `SimulatorHostManager` y `Program.cs`.
- [x] **Refactor**: 0 warnings, verificar `dotnet build` y `dotnet test`.

## 5. Criterios de Aceptación
- [x] `SimulatorProfileLoader` carga `bmd-videohub-chaos.json` y rechaza rangos inválidos con `FormatException`.
- [x] Los 3 simuladores reensamblan correctamente bajo fragmentación TCP de 3–4 bytes con los codecs/drivers reales.
- [x] Videohub emite `VIDEO INPUT STATUS:` en vivo al alternar pérdida de señal SDI (`[F]`).
- [x] `dotnet build` y `dotnet test` terminan con código 0.
