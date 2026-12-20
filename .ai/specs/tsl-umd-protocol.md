# Spec: Protocolo TSL UMD (v3.1 y v5.0)

- **Slug**: `tsl-umd-protocol`
- **Estado**: `done`
- **Fecha**: `2026-12-20`

## 1. Objetivo y No-Objetivos
- **Objetivo**: Añadir soporte completo para **TSL UMD v3.1 y v5.0** basado en `_ref/tsl-umd/src/` (`companion-module-tslproducts-umd`), incorporando la capacidad segregada `ITallyDisplay`, el evento `TallyChangedEvent`, escucha abierta en `UdpTransport`, codec puro `TslUmdCodec` (sin red), driver `TslUmdDriver` y registro dinámico `"TslUmd"` en `DriverFactory`.
- **No-objetivos**: No incluye TSL v4.0 (solo se pidió v3.1 y v5.0), lógica específica de protocolo en `Broadcast.Api` (`if (device is ...)`) ni cambios de UI en `web/`.

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | Enum `TallyState` (`Off`, `Red`, `Green`, `Amber`) y record `UmdUpdate`. | Sí (cero dependencias) |
| `Broadcast.Contracts` | Interfaz `ITallyDisplay` y evento `TallyChangedEvent`. | Sí (solo `Broadcast.Core`) |
| `Broadcast.Transports` | `UdpTransport`: escuchar en `LocalPort` desde cualquier remitente + `BoundLocalPort`. | Sí |
| `Broadcast.Protocols` | `TslUmd/TslUmdModels.cs` y `TslUmd/TslUmdCodec.cs` (`IProtocolCodec<TslUmdMessage>`, puro sin red/E/S). | Sí |
| `Broadcast.Drivers` | `TslUmd/TslUmdDriver.cs` (`IDeviceDriver`, `ITallyDisplay`, reconexión y `CONNECTION_LOST`). | Sí |
| `Broadcast.Infrastructure` | Registro `"TslUmd"` en `DriverFactory` y capacidad `"TallyDisplay"` en `InMemoryDeviceRegistry`. | Sí |
| `Broadcast.Api` | Difusión genérica de `TallyChanged` en `MonitoringHubEvents` y `EventBusBridgeService` (cero `if (device is ...)`). | Sí (cero sockets / `ITransport`) |
| `web/` | Ninguno. | N/A |

## 3. Contratos, DTOs o Esquema Declarativo
- **TSL v3.1 (18 bytes fijos)**: `[0]=0x80+address (0..126)`, `[1]=((brightness&3)<<4)|tallyBits (bits 0..3)`, `[2..17]=16 bytes ASCII imprimible (0x20..0x7E, resto '?') zero-padded`.
- **TSL v5.0 (cabecera 12B + texto, máx. 2048B pre-DLE/STX, LE)**: `PBC(2) VER(1) FLAGS(1) SCREEN(2) INDEX(2) CONTROL(2) LENGTH(2) TEXT(N)`; `CONTROL` = `right|(text<<2)|(left<<4)|(brightness<<6)`. `DLE/STX` (`0xFE 0x02` + `0xFE -> 0xFE 0xFE`) opcional (default `true` TCP, `false` UDP).
- **Puerto por defecto**: `40001`.
- **Confirmación de reglas**: sin `IDevice` monolítica, sin OIDs SNMP literales en `.cs`, sin sockets en `Broadcast.Api`.

## 4. Plan TDD (Red → Green → Refactor)
- [x] **Red**: `TslUmdCodecTests`, `TslUmdDriverTests`, `DriverFactoryTests.Create_TslUmd_ReturnsTallyDisplayDriverOnly` y `TransportTests.UdpTransport_ListensOnConfiguredLocalPort_FromAnySenderPort`.
- [x] **Green**: Implementar `Core` → `Contracts` → `Transports` → `Protocols` → `Drivers` → `Infrastructure` → `Api` (SignalR).
- [x] **Refactor**: 0 warnings, verificar `dotnet build` y `dotnet test`, eliminar `_ref/tsl-umd`.

## 5. Criterios de Aceptación
- [x] `TslUmdCodec` codifica y decodifica tramas reales TSL v3.1 (18 bytes exactos) y v5.0 (ASCII, UTF-16LE, `DLE/STX` fragmentado).
- [x] `TslUmdDriver` cumple ISP (`IDeviceDriver` + `ITallyDisplay`) y publica `TallyChangedEvent` en envío y recepción.
- [x] `DriverFactory` instancia `"TslUmd"` en UDP v3.1 y TCP v5.0 sin cambios acoplados en `Broadcast.Api`.
- [x] `dotnet build` y `dotnet test` terminan con código 0 y `_ref/tsl-umd` queda eliminado.
