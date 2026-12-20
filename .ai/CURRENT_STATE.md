# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-20
- **Rama / HEAD base**: `master` (`1557c3e` + despliegue Docker/SPA en `wwwroot`, sin commit todavía)
- **Estado general**: Plataforma lista para ejecución local y despliegue contenedorizado (`Dockerfile` multi-stage + `docker-compose.yml` + `Broadcast.Api` sirviendo React desde `wwwroot` en producción).

## Última Verificación Conocida
- `dotnet build BroadcastMonitor.sln`: **0 advertencias, 0 errores** (9 proyectos).
- `dotnet test BroadcastMonitor.sln --no-build`: **77/77 superadas** (0 fallidas, 0 omitidas, 4 s).
- `npm run build --prefix web`: **exit 0** (`tsc -b && vite build`, solo 2 avisos benignos `/*#__PURE__*/` de Rollup en `@microsoft/signalr`).
- Auditoría `AGENTS.md`: **0** sockets/`ITransport`/`1.3.6.1` en `Broadcast.Api`.
- Nota: `docker build` / `docker compose` no se ejecutaron en este entorno; el `Dockerfile` y `docker-compose.yml` están listos para construir en un host con Docker.

## Capacidades Implementadas
- Dominio (`Broadcast.Core`) y contratos ISP (`Broadcast.Contracts`).
- Transportes (`Broadcast.Transports`) y codecs puros (`VideohubCodec`, `Swp08Codec`, `SnmpProfileParser`/`Mapper`).
- Drivers: `VideohubDriver`, `Swp08Driver`, `SnmpDeviceDriver`, `SnmpGenericDriver`, simuladores dev.
- Infraestructura: `AppDbContext` (`DeviceConfigurations`, `TelemetrySamples`, `AlarmHistory`, `TopologyLayouts`), `TelemetryRecorderService`, `RetentionCleanupService`, `DriverFactory`, `InMemoryEventBus`, `PollingScheduler`.
- API + SignalR (`Broadcast.Api`): SPA estática (`wwwroot`) + fallback en producción (sin interceptar `/api/*`), creación automática de directorio padre SQLite.
- Frontend (`web/`): gráficas `recharts` (`15m`/`1h`/`24h`), log histórico de alarmas, Matriz XY interactiva y sinóptico `@xyflow/react`.
- Contenedorización: `Dockerfile` (Node 22 → .NET 10 SDK → ASP.NET 10 runtime), `docker-compose.yml` (`./data:/app/data`, `./profiles:/app/profiles:ro`), `.dockerignore`, `README.md`.

## Próximos Pasos Candidatos
1. Hacer commit de los cambios de despliegue Docker si el usuario lo confirma.
2. Probar `docker compose up -d --build` en un host con Docker instalado.
3. Añadir nuevos protocolos solo tras aportar su especificación oficial.
