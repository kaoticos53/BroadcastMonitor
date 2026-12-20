# Spec: Fase 1 — Perfiles de Hardware en JSON para Simuladores (`simulators/*.json`)

- **Slug**: `simulator-hardware-profiles`
- **Estado**: `done`
- **Fecha**: `2026-12-20`

## 1. Objetivo y No-Objetivos
- **Objetivo**: Permitir configurar modelos concretos de hardware en `tools/Broadcast.Simulators` mediante archivos JSON declarativos en `simulators/` (`--profile <ruta.json>`), manteniendo 100 % la compatibilidad con los constructores y flags CLI existentes.
- **No-objetivos**: Escenarios multi-equipo y presets (Fase 2), inyección de fallos/latencia (Fase 3) y Docker Compose (Fase 4).

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `src/*` | Ninguno. | N/A |
| `tools/Broadcast.Simulators` | `Profiles/SimulatorProfileModels.cs`, `Profiles/SimulatorProfileLoader.cs`, soporte de perfiles en `VideohubTcpSimulator`, `Swp08TcpSimulator`, `TslUmdSimulator`, flag `--profile` en `Program.cs`. | Sí (solo `Broadcast.Protocols`) |
| `simulators/` | `bmd-videohub-40x40.json`, `probel-sirius-32x32.json`, `tsl-multiviewer-v5.json`. | N/A |
| `tests/Broadcast.Tests` | `SimulatorProfilesTests.cs`. | Sí |

## 3. Contratos, DTOs o Esquema Declarativo
- Esquema raíz `SimulatorProfile`: `id`, `name`, `protocol` (`Videohub` | `Swp08` | `TslUmd`), `port`, más bloque opcional `videohub` (`modelName`, `videoInputs`, `videoOutputs`, `monitoringOutputs`, `serialPorts`, `inputLabels`, `outputLabels`, `lockedOutputs`, `inputStatuses`), `swp08` (`inputCount`, `outputCount`, `matrices`, `levels`, `protectedDestinations`), `tslUmd` (`version`, `transport`, `dleStx`, `brightness`, `initialDisplays`, `autoCycleMs`).
- Confirmación de reglas: sin `IDevice` monolítica, sin OIDs SNMP literales en `.cs`, sin sockets en `Broadcast.Api`.

## 4. Plan TDD (Red → Green → Refactor)
- [x] **Red**: `SimulatorProfilesTests` (carga/validación de perfiles, Videohub 40×40 con modelo/etiquetas/bloqueos/estados, SW-P-08 multi-nivel con `NAK` en protegidos, TSL UMD inicial + `autoCycleMs`).
- [x] **Green**: Implementar `SimulatorProfileModels`, `SimulatorProfileLoader`, actualizar los 3 simuladores, `--profile` en `Program.cs` y crear los 3 JSON en `simulators/`.
- [x] **Refactor**: 0 warnings, verificar `dotnet build` y `dotnet test`.

## 5. Criterios de Aceptación
- [x] Los 3 perfiles `simulators/*.json` se cargan y validan sin errores.
- [x] `VideohubTcpSimulator`, `Swp08TcpSimulator` y `TslUmdSimulator` reflejan todas las propiedades de su perfil frente a los drivers reales.
- [x] `dotnet build` y `dotnet test` terminan con código 0.
