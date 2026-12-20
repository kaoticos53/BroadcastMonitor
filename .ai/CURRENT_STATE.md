# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-20
- **Rama / HEAD base**: `master` (`50e47a7` + Fase 1 de perfiles JSON para simuladores `simulators/*.json`, sin commit todavía)
- **Estado general**: Simuladores locales configurables mediante perfiles JSON declarativos (`--profile simulators/*.json`) para modelos Videohub 40×40, Pro-Bel Sirius 32×32 y TSL UMD v5.0 Multiviewer.

## Última Verificación Conocida
- `dotnet build BroadcastMonitor.sln`: **0 advertencias, 0 errores** (9 proyectos).
- `dotnet test BroadcastMonitor.sln --no-build`: **93/93 superadas** (0 fallidas, 0 omitidas, 4 s).

## Capacidades Implementadas
- Dominio (`Broadcast.Core`), contratos ISP (`Broadcast.Contracts`), transportes (`Broadcast.Transports`), codecs (`Videohub`, `Swp08`, `TslUmd`, `Snmp`), drivers e infraestructura SQLite.
- API + SignalR (`Broadcast.Api`), Frontend React (`web/`) y Docker (`Dockerfile`, `docker-compose.yml`).
- Simuladores (`tools/Broadcast.Simulators`): `Profiles/SimulatorProfileModels.cs`, `Profiles/SimulatorProfileLoader.cs`, `--profile <ruta.json>`, soporte completo de `modelName`, etiquetas, bloqueos, estados SDI, niveles/protegidos SW-P-08 y `initialDisplays` + `autoCycleMs` TSL UMD.
- Perfiles en `simulators/`: `bmd-videohub-40x40.json`, `probel-sirius-32x32.json`, `tsl-multiviewer-v5.json`.

## Próximos Pasos Candidatos
1. Hacer commit de la Fase 1 (perfiles JSON de simuladores) si el usuario lo confirma.
2. Continuar con la **Fase 2** del plan (escenarios multi-equipo `--scenario` + presets rápidos `--preset`).
