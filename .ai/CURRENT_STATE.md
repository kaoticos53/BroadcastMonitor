# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-20
- **Rama / HEAD base**: `master` (`b2da46b` + protocolo binario Pro-Bel SW-P-08)
- **Estado general**: Dos protocolos reales de matriz (`Videohub` + `Swp08`) y monitorización SNMP genérica operativos con **0 cambios** en `Broadcast.Api` ni `web/` al añadir `Swp08`.

## Última Verificación Conocida
- `dotnet build BroadcastMonitor.sln`: **0 advertencias, 0 errores** (9 proyectos).
- `dotnet test BroadcastMonitor.sln --no-build`: **69/69 superadas** (0 fallidas, 0 omitidas).
- `git status`: **0 archivos modificados** en `src/Broadcast.Api/` ni `web/`.

## Capacidades Implementadas
- Dominio canónico (`Broadcast.Core`) y contratos ISP (`Broadcast.Contracts`).
- Transportes TCP, UDP, Serial y SNMP con backoff exponencial (`Broadcast.Transports`).
- Codecs puros (`Broadcast.Protocols`): Blackmagic `VideohubCodec`, `SnmpProfileParser`/`Mapper`, y binario Pro-Bel `Swp08Codec` (DLE STX/ETX, byte stuffing `0x10`, `BYTE_COUNT`, checksum C2 mod 256, buffer interno `Feed`).
- Drivers (`Broadcast.Drivers`): `VideohubDriver`, `Swp08Driver`, `SnmpDeviceDriver`, `SnmpGenericDriver`, `SimulatedRouterDriver`, `SimulatedTelemetryDriver`.
- Infraestructura: `AppDbContext`, `DriverFactory` (incl. `"Swp08"`), `InMemoryEventBus`, `PollingScheduler`, `SnmpProfileLoader`.
- API + SignalR + UI React (`web/`) + Simulador TCP Videohub (`tools/Broadcast.Simulators`).

## Próximos Pasos Candidatos
1. Hacer commit de `Swp08` si el usuario lo confirma.
2. Añadir un simulador TCP para SW-P-08 en `tools/Broadcast.Simulators` si se desea probar sin hardware.
3. Añadir nuevos protocolos solo tras aportar su especificación oficial.
