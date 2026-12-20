# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-20
- **Rama / HEAD base**: `master` (`7713e8a` + simulador TCP Videohub y reconexión real con alarma `CONNECTION_LOST`)
- **Estado general**: MVP completo + persistencia `DeviceConfigurations` y auto-arranque + simulador TCP real de Videohub validando conmutación, caída y reconexión.

## Última Verificación Conocida
- `dotnet build BroadcastMonitor.sln`: **0 advertencias, 0 errores** (9 proyectos incl. `tools/Broadcast.Simulators`).
- `dotnet test BroadcastMonitor.sln --no-build`: **60/60 superadas** (0 fallidas, 0 omitidas).
- `npm run build --prefix web`: **OK** (sin cambios en `web/` en esta sesión).

## Capacidades Implementadas
- Dominio canónico (`Broadcast.Core`) y contratos ISP (`Broadcast.Contracts`, incl. `IRouterControl.TakeAsync`).
- Transportes TCP, UDP, Serial y SNMP con backoff exponencial (`Broadcast.Transports`).
- Codecs puros Videohub y perfiles SNMP JSON (`Broadcast.Protocols`).
- Drivers: `VideohubDriver` (`TakeAsync`, FIFO 4, reconexión automática + alarma `CONNECTION_LOST`), `SnmpDeviceDriver`, `SnmpGenericDriver`, `SimulatedRouterDriver`, `SimulatedTelemetryDriver`.
- Infraestructura: `AppDbContext`, `DriverFactory`, `InMemoryEventBus`, `PollingScheduler`, `SnmpProfileLoader`.
- API + Tiempo real: Minimal APIs (`/api/devices`, `/api/alarms`, `/take`, `/ack`, `/api/config/*`) + `DeviceManagerService` + SignalR `/hubs/monitoring`.
- Frontend MCR React (`web/`) con modal `DeviceConfigModal`.
- Simulador de consola real `tools/Broadcast.Simulators` (`VideohubTcpSimulator`, puerto `9990`, broadcast multi-cliente, teclas `[D]`/`[R]`/`[S]`/`[Q]`).

## Próximos Pasos Candidatos
1. Hacer commit del simulador TCP y mejoras de reconexión si el usuario lo confirma.
2. Probar `tools/Broadcast.Simulators` junto a `Broadcast.Api` y `web/` añadiendo un dispositivo `Videohub` (`127.0.0.1:9990`) desde el modal `Manage`.
3. Añadir nuevos codecs/drivers solo tras aportar especificación oficial.
