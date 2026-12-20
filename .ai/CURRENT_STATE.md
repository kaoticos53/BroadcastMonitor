# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-20
- **Rama / HEAD base**: `master` (`68cbf35` + Fase 3 inyección de fallos/latencia/fragmentación TCP, sin commit todavía)
- **Estado general**: **100 tests en verde**; simuladores con perfiles JSON, presets, escenarios multi-equipo e inyección de fallos/latencia/fragmentación TCP (`[F]` pérdida SDI, `[L]` latencia alta).

## Última Verificación Conocida
- `dotnet build BroadcastMonitor.sln`: **0 advertencias, 0 errores** (9 proyectos).
- `dotnet test BroadcastMonitor.sln --no-build`: **100/100 superadas** (0 fallidas, 0 omitidas, 4 s).

## Capacidades Implementadas
- Dominio (`Broadcast.Core`), contratos ISP (`Broadcast.Contracts`), transportes (`Broadcast.Transports`), codecs (`Videohub`, `Swp08`, `TslUmd`, `Snmp`), drivers e infraestructura SQLite.
- API + SignalR (`Broadcast.Api`), Frontend React (`web/`) y Docker (`Dockerfile`, `docker-compose.yml`).
- Simuladores (`tools/Broadcast.Simulators`): `SimulatorProfileLoader`, `SimulatorPresetCatalog`, `SimulatorScenarioLoader`, `SimulatorHostManager`, `FaultInjector` (`FaultInjectionOptions`), `--profile`, `--preset`, `--scenario`, teclas `[D]`/`[R]`/`[F]`/`[L]`/`[T]`/`[S]`/`[Q]`.
- Perfiles y escenarios en `simulators/`: `bmd-videohub-40x40.json`, `bmd-videohub-chaos.json`, `probel-sirius-32x32.json`, `tsl-multiviewer-v5.json`, `studio-a.json`.

## Próximos Pasos Candidatos
1. Hacer commit de la **Fase 3** si el usuario lo confirma.
2. Continuar con la **Fase 4** (Docker Compose con perfil opcional `simulators`, `tools/Broadcast.Simulators/Dockerfile` y actualización de `README.md`).
