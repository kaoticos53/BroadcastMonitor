# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-20
- **Rama / HEAD base**: `master` (`e708ebd` + persistencia `DeviceConfigurations`, `DriverFactory`, `DeviceManagerService`, `/api/config/*` y modal en `web/`)
- **Estado general**: MVP + port Videohub + SNMP genérico + simulación dev + persistencia real y arranque automático de dispositivos en caliente operativos.

## Última Verificación Conocida
- `dotnet build BroadcastMonitor.sln`: **0 advertencias, 0 errores**.
- `dotnet test BroadcastMonitor.sln --no-build`: **58/58 superadas** (0 fallidas, 0 omitidas).
- `npm run build --prefix web`: **OK** (`tsc -b && vite build`).
- Auditoría de OIDs (`1.3.6.1`) en `.cs`: **0** coincidencias.
- Auditoría de aislamiento en `Broadcast.Api`: **0** referencias a `ITransport`/sockets.

## Capacidades Implementadas
- Dominio canónico (`Broadcast.Core`): incluye `DeviceConfiguration`.
- Contratos ISP (`Broadcast.Contracts`): incluye `IDriverFactory`, `IDeviceManager`, `IDeviceConfigurationRepository`.
- Transportes TCP, UDP, Serial y SNMP con backoff exponencial (`Broadcast.Transports`).
- Codecs puros Videohub y perfiles SNMP JSON (`Broadcast.Protocols`).
- Drivers: `VideohubDriver`, `SnmpDeviceDriver`, `SnmpGenericDriver`, `SimulatedRouterDriver`, `SimulatedTelemetryDriver` (`Broadcast.Drivers`).
- Infraestructura: `AppDbContext` (`DeviceConfigurations`, `devices`, `alarms`), `SqliteDeviceConfigurationRepository`, `DriverFactory`, `InMemoryEventBus`, `PollingScheduler`, `SnmpProfileLoader`.
- API + Tiempo real: `/api/devices`, `/api/alarms`, `/take`, `/ack`, `/api/config/devices` (CRUD), `/api/config/profiles`, `/api/config/drivers`, `DeviceManagerService` (auto-start + hot reload) y SignalR `/hubs/monitoring`.
- Frontend MCR React (`web/`): paneles en vivo + modal `DeviceConfigModal` para crear/editar/borrar configuraciones de equipos.

## Próximos Pasos Candidatos
1. Hacer commit de esta feature si el usuario lo confirma.
2. Añadir pruebas de conexión ("Test Connection") o carga/edición de perfiles SNMP desde la UI.
3. Añadir nuevos codecs/drivers solo tras aportar su especificación oficial.
