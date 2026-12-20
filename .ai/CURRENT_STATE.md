# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-20
- **Rama / HEAD base**: `master` (`59dfa91` + Fase 2 escenarios multi-equipo `--scenario` y `--preset`, sin commit todavía)
- **Estado general**: Estudio completo simulable desde un solo comando (`--scenario simulators/studio-a.json`) o con presets integrados (`--preset videohub-40x40 | swp08-32x32 | tsl-v5-multiviewer`).

## Última Verificación Conocida
- `dotnet build BroadcastMonitor.sln`: **0 advertencias, 0 errores** (9 proyectos).
- `dotnet test BroadcastMonitor.sln --no-build`: **96/96 superadas** (0 fallidas, 0 omitidas, 2 s).

## Capacidades Implementadas
- Dominio (`Broadcast.Core`), contratos ISP (`Broadcast.Contracts`), transportes (`Broadcast.Transports`), codecs (`Videohub`, `Swp08`, `TslUmd`, `Snmp`), drivers e infraestructura SQLite.
- API + SignalR (`Broadcast.Api`), Frontend React (`web/`) y Docker (`Dockerfile`, `docker-compose.yml`).
- Simuladores (`tools/Broadcast.Simulators`): `SimulatorProfileLoader`, `SimulatorPresetCatalog`, `SimulatorScenarioLoader`, `SimulatorHostManager`, `--profile`, `--preset`, `--scenario`.
- Perfiles y escenarios en `simulators/`: `bmd-videohub-40x40.json`, `probel-sirius-32x32.json`, `tsl-multiviewer-v5.json`, `studio-a.json`.

## Próximos Pasos Candidatos
1. Hacer commit de la Fase 2 si el usuario lo confirma.
2. Continuar con la **Fase 3** del plan (simulación de fallos, latencia y fragmentación TCP) y **Fase 4** (Docker Compose para simuladores).
