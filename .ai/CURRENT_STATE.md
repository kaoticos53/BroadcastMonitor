# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-20
- **Rama / HEAD base**: `master` (`a9331f5` + cambios de gobernanza `.ai/` y `AGENTS.md`)
- **Estado general**: MVP completo (fases 0–5), port Videohub completo, SNMP genérico declarativo, simulación en desarrollo y `run.ps1` operativos.

## Última Verificación Conocida
- `dotnet build BroadcastMonitor.sln`: **0 advertencias, 0 errores**.
- `dotnet test BroadcastMonitor.sln --no-build`: **49/49 superadas** (0 fallidas, 0 omitidas).
- `npm run build --prefix web`: **OK** (`tsc -b && vite build`).
- Auditoría de OIDs (`1.3.6.1`) en `.cs`: **0** coincidencias.
- Auditoría de aislamiento en `Broadcast.Api`: **0** referencias a `ITransport`/sockets.
- `run.ps1` / `run.ps1 -stop`: ciclo completo verificado (`localhost:5000/api/health` y `localhost:5173`).

## Capacidades Implementadas
- Dominio canónico (`Broadcast.Core`) y contratos ISP (`Broadcast.Contracts`).
- Transportes resilientes TCP, UDP, Serial y SNMP con backoff exponencial (`Broadcast.Transports`).
- Codecs puros: Blackmagic Videohub y perfiles SNMP JSON (`Broadcast.Protocols`).
- Drivers: `VideohubDriver`, `SnmpDeviceDriver`, `SnmpGenericDriver`, `SimulatedRouterDriver`, `SimulatedTelemetryDriver` (`Broadcast.Drivers`).
- Infraestructura: `InMemoryEventBus`, `PollingScheduler`, `SnmpProfileLoader`, registro/estado en memoria y SQLite EF Core (`Broadcast.Infrastructure`).
- API + Tiempo real: Minimal APIs (`/devices`, `/parameters`, `/ports`, `/crosspoints`, `/take`, `/commands`, `/alarms`, `/ack`) + SignalR `/hubs/monitoring` (`Broadcast.Api`).
- Frontend MCR React + TypeScript + Vite conectado por `@microsoft/signalr` (`web/`).

## Próximos Pasos Candidatos
1. Activación/ciclo de vida dinámico de drivers reales (Videohub/SNMP) al crear o editar dispositivos vía API.
2. Persistencia y gestión de perfiles SNMP desde API/UI (`profiles/`).
3. Nuevos codecs/drivers solo tras recibir especificación oficial del protocolo.
