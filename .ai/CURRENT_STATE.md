# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-20
- **Rama / HEAD base**: `master` (`e4746d7` + protocolo **TSL UMD v3.1 y v5.0**, sin commit todavía)
- **Estado general**: Soportados `Videohub`, `Swp08`, `TslUmd` (v3.1/v5.0 sobre UDP/TCP), `SnmpGeneric`, histórico/retención SQLite, UI React (`recharts`, Matriz XY, `@xyflow/react`) y despliegue Docker.

## Última Verificación Conocida
- `dotnet build BroadcastMonitor.sln`: **0 advertencias, 0 errores** (9 proyectos).
- `dotnet test BroadcastMonitor.sln --no-build`: **87/87 superadas** (0 fallidas, 0 omitidas, 2 s; `_ref/tsl-umd` eliminado).
- Auditoría `AGENTS.md`: **0** sockets/`ITransport`/`1.3.6.1`/`TslUmdDriver` en `Broadcast.Api`.

## Capacidades Implementadas
- Dominio (`Broadcast.Core`): incluye `TallyState`, `UmdUpdate`, `TelemetrySample`, `AlarmHistoryEntry`, `Topology*`.
- Contratos ISP (`Broadcast.Contracts`): `ITallyDisplay`, `TallyChangedEvent`, `IRouterControl`, `ITelemetryProvider`, `IAlarmSource`, repositorios de histórico y topología.
- Transportes (`Broadcast.Transports`): `TcpTransport`, `UdpTransport` (escucha abierta en `LocalPort` + `BoundLocalPort`), `SerialTransport`, `SnmpTransport`.
- Codecs puros (`Broadcast.Protocols`): `VideohubCodec`, `Swp08Codec`, `TslUmdCodec` (v3.1 18B y v5.0 ASCII/UTF-16LE + `DLE/STX`), `SnmpProfileParser`/`Mapper`.
- Drivers (`Broadcast.Drivers`): `VideohubDriver`, `Swp08Driver`, `TslUmdDriver`, `SnmpDeviceDriver`, `SnmpGenericDriver`, simuladores dev.
- Infraestructura: `DriverFactory` (incl. `"TslUmd"`), `InMemoryDeviceRegistry` (incl. `"TallyDisplay"`), `AppDbContext`, `TelemetryRecorderService`, `RetentionCleanupService`, `InMemoryEventBus`, `PollingScheduler`.
- API + SignalR (`Broadcast.Api`): `TallyChanged` difundido en `MonitoringHub`, SPA estática en producción, `GET/PUT /api/topology`, histórico.
- Contenedorización: `Dockerfile`, `docker-compose.yml`, `.dockerignore`, `README.md`.

## Próximos Pasos Candidatos
1. Hacer commit de **TSL UMD** si el usuario lo confirma.
2. Añadir vista/panel de tallies UMD en `web/` si se requiere operar pantallas `ITallyDisplay` desde el navegador.
3. Añadir nuevos protocolos solo tras aportar su especificación oficial.
