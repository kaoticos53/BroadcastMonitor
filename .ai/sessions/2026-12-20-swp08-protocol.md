# Sesión 2026-12-20 — Protocolo Pro-Bel SW-P-08

## Objetivo
Añadir el segundo protocolo de matriz (**Pro-Bel SW-P-08** TCP/IP) sin tocar `Broadcast.Api` ni `web/` para validar la genericidad de `ITransport`, `IProtocolCodec<T>` e `IRouterControl`.

## Cambios Clave
- Spec SDD: `.ai/specs/swp08-protocol-driver.md` (`done`).
- `Broadcast.Protocols/Swp08`: `Swp08Models` (`DefaultPort = 8910`, constantes `DLE/STX/ETX/ACK/NAK`) y `Swp08Codec` (stuffing `0x10 -> 0x10 0x10`, `BYTE_COUNT`, checksum C2 mod 256, `CrosspointConnect 0x02`, `CrosspointTally 0x03`, `ACK`/`NAK`, buffer interno `Feed`).
- `Broadcast.Drivers/Swp08`: `Swp08Driver` (`IDeviceDriver`, `IRouterControl`) reutilizando `TcpTransport`, `Swp08Codec.Feed`, `CrosspointChangedEvent` y reconexión/`CONNECTION_LOST`.
- `Broadcast.Infrastructure/Runtime/DriverFactory.cs`: registro `"Swp08"` leyendo `matrix`, `level`, `inputCount`, `outputCount` opcionales de `SettingsJson`.
- Tests TDD (Red → Green): `Swp08CodecTests`, `Swp08DriverTests`, `DriverFactoryTests.Create_Swp08_ReturnsRouterDriverOnly`.

## Decisiones
- Ver ADR-08 en `.ai/MEMORY.md`. **0 cambios** en `src/Broadcast.Api/` y `web/`.

## Verificación
- `dotnet build BroadcastMonitor.sln`: 0 advertencias, 0 errores.
- `dotnet test BroadcastMonitor.sln --no-build`: 69/69 superadas (0 fallidas, 0 omitidas).

## Siguiente Paso
Hacer commit de los cambios si el usuario lo confirma.
