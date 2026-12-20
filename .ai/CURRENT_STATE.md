# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-20
- **Rama / HEAD base**: `master` (`87ade30` + Fase 4 Docker Compose de simuladores y `--bind`, sin commit todavía)
- **Estado general**: Las **4 fases** de simuladores configurables están completas: perfiles JSON, presets, escenarios multi-equipo, inyección de fallos/latencia/fragmentación TCP y despliegue opcional en Docker Compose (`--profile simulators`). **101/101 tests en verde**.

## Última Verificación Conocida
- `dotnet build BroadcastMonitor.sln`: **0 advertencias, 0 errores** (9 proyectos).
- `dotnet test BroadcastMonitor.sln --no-build`: **101/101 superadas** (0 fallidas, 0 omitidas, 4 s).
- `npm run build --prefix web`: **exit 0** (`tsc -b && vite build`, solo 2 avisos benignos `/*#__PURE__*/` de Rollup en `@microsoft/signalr`).
- Nota: `docker compose --profile simulators build` no se ejecutó en este entorno sin daemon Docker.

## Capacidades Implementadas
- Dominio (`Broadcast.Core`), contratos ISP (`Broadcast.Contracts`), transportes (`Broadcast.Transports`), codecs (`Videohub`, `Swp08`, `TslUmd`, `Snmp`), drivers e infraestructura SQLite.
- API + SignalR (`Broadcast.Api`), Frontend React (`web/` con `recharts`, Matriz XY y `@xyflow/react`).
- Simuladores (`tools/Broadcast.Simulators`): perfiles JSON (`simulators/*.json`), `--preset`, `--scenario`, `--bind` / `SIMULATOR_BIND_ADDRESS`, `FaultInjector` (`[F]` pérdida SDI, `[L]` latencia alta) y `Dockerfile` multi-stage (`dotnet/runtime:10.0`).
- Docker (`Dockerfile`, `tools/Broadcast.Simulators/Dockerfile`, `docker-compose.yml` con perfil opcional `simulators`, `.dockerignore`, `README.md`).

## Próximos Pasos Candidatos
1. Hacer commit de la **Fase 4** si el usuario lo confirma.
2. Probar `docker compose --profile simulators up -d --build` en un host con Docker.
3. Añadir vista/panel de tallies UMD (`ITallyDisplay`) en `web/` o nuevos protocolos tras aportar su especificación oficial.
