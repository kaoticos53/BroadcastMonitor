# Sesión 2026-12-20 — Protocolo TSL UMD (v3.1 y v5.0)

- **Objetivo**: Portar **TSL UMD v3.1 y v5.0** desde `bitfocus/companion-module-tslproducts-umd` (`_ref/tsl-umd`, eliminado tras verificar), añadiendo `ITallyDisplay`, `TallyChangedEvent`, escucha abierta en `UdpTransport`, `TslUmdCodec`, `TslUmdDriver` y registro `"TslUmd"` en `DriverFactory`.
- **Spec**: `.ai/specs/tsl-umd-protocol.md` (`done`).

## Cambios Clave
- `Broadcast.Core`: `TallyState.cs`, `UmdUpdate.cs`.
- `Broadcast.Contracts`: `ITallyDisplay.cs`, `Events/TallyChangedEvent.cs`.
- `Broadcast.Transports`: `UdpTransport.cs` (envío con `RemoteHost`/`RemotePort`, escucha abierta en `LocalPort`, propiedad `BoundLocalPort`).
- `Broadcast.Protocols`: `TslUmd/TslUmdModels.cs`, `TslUmd/TslUmdCodec.cs` (v3.1 18B + v5.0 LE ASCII/UTF-16LE + `DLE/STX` `0xFE 0x02`, buffer `Feed`).
- `Broadcast.Drivers`: `TslUmd/TslUmdDriver.cs` (`IDeviceDriver`, `ITallyDisplay`, reconexión y `CONNECTION_LOST`, acción `"send_umd"`).
- `Broadcast.Infrastructure`: `DriverFactory.cs` (`"TslUmd"`) e `InMemoryDeviceRegistry.cs` (`"TallyDisplay"`).
- `Broadcast.Api`: `TallyChanged` en `MonitoringHubEvents` y `EventBusBridgeService` (cero `if (device is ...)`).
- `tests/Broadcast.Tests`: `TslUmdCodecTests.cs`, `TslUmdDriverTests.cs`, `DriverFactoryTests.Create_TslUmd_ReturnsTallyDisplayDriverOnly` y `TransportTests.UdpTransport_ListensOnConfiguredLocalPort_FromAnySenderPort`.

## Decisiones
- **ADR-12**: Puerto por defecto `40001`; TSL v5.0 envuelve en `DLE/STX` por defecto en TCP y sin envolver en UDP (`dleStx` configurable). `EnumerateRunes()` garantiza truncado/sanitización correcta con caracteres fuera del BMP.

## Verificación
- `dotnet build BroadcastMonitor.sln`: **0 advertencias, 0 errores**.
- `dotnet test BroadcastMonitor.sln --no-build`: **87/87 superadas** (0 fallidas, 0 omitidas; 1ª pasada tuvo 1 flakiness en `TcpTransport_...` que pasó en la 2ª).
- Eliminado `_ref/tsl-umd`.
- Auditoría: **0** sockets/`ITransport`/`1.3.6.1`/`TslUmdDriver` en `Broadcast.Api`.

## Siguiente Paso
- Hacer commit de **TSL UMD** si el usuario lo confirma.
