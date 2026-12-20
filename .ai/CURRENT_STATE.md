# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-20
- **Rama / HEAD base**: `master` (`fb2a1e9` + simuladores adicionales en `tools/Broadcast.Simulators`, sin commit todavía)
- **Estado general**: Simuladores locales completos para **Videohub** (tamaño configurable `--inputs`/`--outputs`), **Pro-Bel SW-P-08** y **TSL UMD** (v3.1/v5.0, UDP/TCP) validados extremo a extremo contra los drivers reales.

## Última Verificación Conocida
- `dotnet build BroadcastMonitor.sln`: **0 advertencias, 0 errores** (9 proyectos).
- `dotnet test BroadcastMonitor.sln --no-build`: **89/89 superadas** (0 fallidas, 0 omitidas, 2 s).

## Capacidades Implementadas
- Dominio (`Broadcast.Core`) y contratos ISP (`Broadcast.Contracts`).
- Transportes (`Broadcast.Transports`) y codecs puros (`VideohubCodec`, `Swp08Codec`, `TslUmdCodec`, `SnmpProfileParser`/`Mapper`).
- Drivers (`Broadcast.Drivers`): `VideohubDriver`, `Swp08Driver`, `TslUmdDriver`, `SnmpDeviceDriver`, `SnmpGenericDriver`, simuladores dev.
- Infraestructura: `DriverFactory`, `InMemoryDeviceRegistry`, `AppDbContext`, `TelemetryRecorderService`, `RetentionCleanupService`, `InMemoryEventBus`, `PollingScheduler`.
- API + SignalR (`Broadcast.Api`) + Frontend React (`web/`) + Docker (`Dockerfile`, `docker-compose.yml`).
- Simuladores (`tools/Broadcast.Simulators`): `VideohubTcpSimulator` (`--inputs`/`--outputs`), `Swp08TcpSimulator`, `TslUmdSimulator` (UDP/TCP, v3.1/v5.0) con CLI unificado y controles `[D]`/`[R]`/`[T]`/`[S]`/`[Q]`.

## Próximos Pasos Candidatos
1. Hacer commit de los simuladores adicionales si el usuario lo confirma.
2. Añadir vista/panel de tallies UMD en `web/` si se requiere operar pantallas `ITallyDisplay` desde el navegador.
3. Añadir nuevos protocolos solo tras aportar su especificación oficial.
