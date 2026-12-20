# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-20
- **Rama / HEAD base**: `master` (`02b212c` + Fase 6 CI/CD y perfiles SNMP RFC sin commit todavía)
- **Estado general**: Las **6 fases** del plan (integración TSL/NMOS, `NmosHttpSimulator`, Lock/Unlock + *Salvos* MCR, NMOS WebSocket/disconnect, Auth/RBAC + `AuditLogs`, y CI GitHub Actions + perfiles SNMP estándar) están **completas y verificadas** (**0 advertencias**, **130/130 tests en verde**).

## Última Verificación Conocida
- `dotnet build BroadcastMonitor.sln`: **0 advertencias, 0 errores** (9 proyectos).
- `dotnet test BroadcastMonitor.sln --no-build`: **130/130 superadas** (0 fallidas, 0 omitidas, 4 s).
- `npm run build --prefix web`: **exit 0** (`tsc -b && vite build`, solo 2 avisos benignos `/*#__PURE__*/` de Rollup en `@microsoft/signalr`).
- Auditoría `AGENTS.md`: **0** OIDs SNMP literales (`1.3.6.1`) en `src/` y `tests/`.

## Capacidades Implementadas
- **Dominio/Contratos/Transportes/Codecs/Drivers**: Videohub (`IRouterControl` + `IRouterLockControl`), SW-P-08, TSL UMD v3.1/v5.0 (`ITallyDisplay`), AMWA NMOS IS-04 v1.3 (HTTP + WS fallback) + IS-05 v1.1 (route + disconnect) y SNMP genérico declarativo.
- **API + SignalR (`Broadcast.Api`)**: auth opcional (`Auth:Enabled=false`), JWT HS256 / `X-Api-Key` / `?access_token=`, RBAC `Viewer`/`Operator`/`Admin`, `AuditLogs` con retención, `/tallies`, `/outputs/{idx}/lock|unlock`, `/salvos`, `/history`, `/topology`, `/config`.
- **Frontend (`web/`)**: Matriz XY+Lock, `SalvoPanel`, `TallyDisplayPanel`, `DeviceDetailPanel` (`recharts`), `TopologyView` (`@xyflow/react`), `LoginModal`, `AuditLogPanel`, `DeviceConfigModal`.
- **Perfiles SNMP (`profiles/`)**: `generic-mib2.json`, `windows-lhm.json`, `ups-rfc1628.json`, `switch-ifmib.json`, `host-resources-rfc2790.json`.
- **Simuladores (`tools/Broadcast.Simulators`)**: Videohub, SW-P-08, TSL UMD, `NmosHttpSimulator` (`8010`) y Docker Compose (`--profile simulators`).
- **CI/CD**: `.github/workflows/ci.yml` (`build-and-test` + `docker-build`).

## Próximos Pasos Candidatos
1. Hacer commit de la **Fase 6** si el usuario lo confirma.
2. Probar `docker compose --profile simulators up -d --build` en un host con Docker daemon y hardware/registry real (`rhastie/nmos-cpp`).
3. Añadir nuevos protocolos propietarios en `docs/DRIVERS_BACKLOG.md` a medida que se aporte su especificación oficial.
