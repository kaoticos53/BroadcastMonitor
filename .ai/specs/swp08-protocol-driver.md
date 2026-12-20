# Spec: Protocolo Pro-Bel SW-P-08 (`Swp08Codec` + `Swp08Driver`)

- **Slug**: `swp08-protocol-driver`
- **Estado**: `done`
- **Fecha**: `2026-12-20`

## 1. Objetivo y No-Objetivos
- **Objetivo**: añadir soporte para el protocolo binario **Pro-Bel SW-P-08** sobre TCP/IP reutilizando `TcpTransport`, `IRouterControl` e `IEventBus` para validar la extensibilidad real de las interfaces sin modificar `Broadcast.Api` ni `web/`.
- **No-objetivos**: comandos de nombres/etiquetas extendidos, protect/salvo o cambios en `Broadcast.Api` / React.

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | Sin cambios | N/A |
| `Broadcast.Contracts` | Sin cambios | N/A |
| `Broadcast.Transports` | Sin cambios (reutiliza `TcpTransport`) | N/A |
| `Broadcast.Protocols` | `Swp08/Swp08Models.cs`, `Swp08/Swp08Codec.cs` (puros, sin red) | Sí |
| `Broadcast.Drivers` | `Swp08/Swp08Driver.cs` (`IDeviceDriver`, `IRouterControl`) | Sí |
| `Broadcast.Infrastructure` | Registrar `"Swp08"` en `DriverFactory` | Sí |
| `Broadcast.Api` | **0 cambios** | Sí |
| `web/` | **0 cambios** | Sí |

## 3. Formato Binario SW-P-08
- Delimitadores: `DLE STX` (`0x10 0x02`), `DLE ETX` (`0x10 0x03`).
- Control de enlace: `ACK` (`0x10 0x06`), `NAK` (`0x10 0x15`).
- *Byte stuffing*: todo byte `0x10` dentro de `DATA`, `BYTE_COUNT` o `CHECKSUM` se codifica como `0x10 0x10` y se des-escapa al decodificar.
- `BYTE_COUNT`: longitud de `DATA` sin stuffing.
- `CHECKSUM`: complemento a dos módulo 256 de `(sum(DATA) + BYTE_COUNT)` sin stuffing.
- Comandos soportados: `CrosspointConnect` (`0x02`) y `CrosspointTally` (`0x03`) con payload de 5 bytes `[cmd, matLvl, multiplier, destLo, srcLo]` (índices `0..1023`).

## 4. Plan TDD (Red → Green → Refactor)
- [ ] **Red**: `Swp08CodecTests` (stuffing con `0x10`, checksum en `0x10`, índices > 127, `ACK`/`NAK`, fragmentación y checksum/byteCount inválidos).
- [ ] **Red**: `Swp08DriverTests` (ISP, `TakeAsync` con stuffing + `ACK`, `CrosspointTally` → `CrosspointChangedEvent`, rechazo por `NAK`).
- [ ] **Red**: `DriverFactoryTests.Create_Swp08_ReturnsRouterDriverOnly`.
- [ ] **Green**: `Swp08Models`, `Swp08Codec`, `Swp08Driver` y registro en `DriverFactory`.
- [ ] **Refactor**: `0 warnings`, verificar 0 cambios en `Broadcast.Api`/`web/`, `dotnet build` y `dotnet test`.

## 5. Criterios de Aceptación
- [ ] `Destination = 16 (0x10)` o `Source = 16 (0x10)` aplican y revierten *byte stuffing* correctamente.
- [ ] Buffer interno de `Swp08Codec` reconstruye tramas divididas en múltiples fragmentos.
- [ ] Checksum o `BYTE_COUNT` inválidos lanzan `InvalidDataException` y permiten recuperarse.
- [ ] `Swp08` seleccionable desde `DriverFactory` sin añadir condicionales en `Broadcast.Api` ni en `web/`.
- [ ] `dotnet build` y `dotnet test` terminan con código 0.
