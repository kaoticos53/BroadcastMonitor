# Spec: Simuladores Adicionales (Pro-Bel SW-P-08, TSL UMD y Videohub Configurable)

- **Slug**: `additional-simulators`
- **Estado**: `done`
- **Fecha**: `2026-12-20`

## 1. Objetivo y No-Objetivos
- **Objetivo**: Añadir simuladores locales en `tools/Broadcast.Simulators` para **Pro-Bel SW-P-08** (`Swp08TcpSimulator`, puerto default `8910`) y **TSL UMD v3.1/v5.0** (`TslUmdSimulator`, UDP/TCP, puerto default `40001`), además de parámetros CLI `--protocol`, `--port`, `--inputs`, `--outputs`, `--version` y `--transport` en `Program.cs` para poder emular también matrices Videohub de cualquier tamaño (p. ej. 40×40).
- **No-objetivos**: No incluye simulador SNMP ni cambios en la API HTTP o UI React.

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `src/*` | Ninguno. | N/A |
| `tools/Broadcast.Simulators` | `Swp08TcpSimulator.cs`, `TslUmdSimulator.cs`, CLI multi-protocolo en `Program.cs`. | Sí (solo `Broadcast.Protocols`) |
| `tests/Broadcast.Tests` | `SimulatorsIntegrationTests.cs` (SW-P-08 + TSL UMD UDP v3.1 y TCP v5.0). | Sí |
| `README.md` | Documentar `--protocol`, `--inputs`/`--outputs`, `--version`, `--transport`. | N/A |

## 3. Contratos, DTOs o Esquema Declarativo
- **CLI `tools/Broadcast.Simulators`**: `--protocol videohub|swp08|tslumd` (default `videohub`), `--port <n>`, `--inputs <n>`, `--outputs <n>`, `--version 3.1|5.0`, `--transport udp|tcp`.
- **Confirmación de reglas**: sin `IDevice` monolítica, sin OIDs SNMP literales en `.cs`, sin sockets en `Broadcast.Api`.

## 4. Plan TDD (Red → Green → Refactor)
- [x] **Red**: `SimulatorsIntegrationTests` (`Swp08TcpSimulator_WithSwp08Driver_RoutesCrosspointsAndHandlesReconnect`, `TslUmdSimulator_UdpV31_And_TcpV50_WorkEndToEndWithTslUmdDriver`).
- [x] **Green**: Implementar `Swp08TcpSimulator`, `TslUmdSimulator` y `Program.cs`.
- [x] **Refactor**: 0 warnings, verificar `dotnet build` y `dotnet test`.

## 5. Criterios de Aceptación
- [x] `Swp08TcpSimulator` acepta `CrosspointConnect`, responde `ACK`, difunde `CrosspointTally` y soporta caída/reanudación con reconexión de `Swp08Driver`.
- [x] `TslUmdSimulator` opera en UDP v3.1 y TCP v5.0 (`DLE/STX`) bidireccionalmente con `TslUmdDriver`.
- [x] `dotnet build` y `dotnet test` terminan con código 0.
