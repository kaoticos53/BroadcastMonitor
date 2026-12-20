# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-20
- **Rama / HEAD base**: `master` (`00521a1` + Fase 5 Seguridad/RBAC + `AuditLog` sin commit todavía)
- **Estado general**: **Fase 4** confirmada (`00521a1`) y **Fase 5** (Auth JWT HS256 puro BCL + API Key, RBAC `Viewer`/`Operator`/`Admin`, `AuditLogs` en SQLite con retención, `LoginModal` y `AuditLogPanel`) completada y verificada con **0 advertencias**, **129/129 tests en verde** y `npm run build` en verde.

## Última Verificación Conocida
- `dotnet build BroadcastMonitor.sln`: **0 advertencias, 0 errores** (9 proyectos).
- `dotnet test BroadcastMonitor.sln --no-build`: **129/129 superadas** (0 fallidas, 0 omitidas, 4 s).
- `npm run build --prefix web`: **exit 0** (`tsc -b && vite build`, solo 2 avisos benignos `/*#__PURE__*/` de Rollup en `@microsoft/signalr`).

## Capacidades Implementadas
- Dominio (`Broadcast.Core`): incluye `RoutingSalvo`, `UserRole`, `AuditLogEntry`.
- Contratos ISP (`Broadcast.Contracts`): `IHttpRestTransport`, `IWebSocketClientFactory`, `ITallyDisplay`, `IRouterControl`, `IRouterLockControl`, `ISalvoRepository`, `IAuditLogRepository`, `RouterInventoryChangedEvent`.
- Transportes (`Tcp`, `Udp`, `Serial`, `Snmp`, `HttpRest`, `WebSocketClientFactory`), codecs puros (`Videohub`, `Swp08`, `TslUmd`, `Snmp`, `NmosJsonCodec`) y drivers dinámicos en `DriverFactory`.
- API + SignalR (`Broadcast.Api`): auth opcional (`Auth:Enabled=false` default), JWT HS256 + `X-Api-Key` + `?access_token=`, RBAC por endpoint y auditoría en `AuditLogs` (`/api/audit`).
- Frontend (`web/`): `LoginModal`, pill de rol/login en `StatusBar`, pestaña `Audit Log`, Matriz XY+Lock, `SalvoPanel`, `TallyDisplayPanel`, `DeviceDetailPanel`, `TopologyView`, `DeviceConfigModal`.
- Simuladores (`tools/Broadcast.Simulators`: Videohub, SW-P-08, TSL UMD, `NmosHttpSimulator` `8010`) y Docker Compose (`--profile simulators`).

## Próximos Pasos Candidatos
1. Hacer commit de la **Fase 5** si el usuario lo confirma.
2. Completar **Fase 6** (CI GitHub Actions `.github/workflows/ci.yml` + perfiles SNMP estándar adicionales en `profiles/`).
