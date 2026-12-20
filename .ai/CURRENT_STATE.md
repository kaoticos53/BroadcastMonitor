# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-20
- **Rama / HEAD base**: `master` (`9cfb5d6` + Fase 3 `IRouterLockControl` y *Salvos* MCR sin commit todavía)
- **Estado general**: **Fase 2** confirmada (`9cfb5d6`) y **Fase 3** (Lock/Unlock vía `IRouterLockControl` + *Salvos* multi-crosspoint en SQLite + UI `SalvoPanel`) completada y verificada con **0 advertencias**, **122/122 tests en verde** y `npm run build` en verde.

## Última Verificación Conocida
- `dotnet build BroadcastMonitor.sln`: **0 advertencias, 0 errores** (9 proyectos).
- `dotnet test BroadcastMonitor.sln --no-build`: **122/122 superadas** (0 fallidas, 0 omitidas, 4 s).
- `npm run build --prefix web`: **exit 0** (`tsc -b && vite build`, solo 2 avisos benignos `/*#__PURE__*/` de Rollup en `@microsoft/signalr`).
- Auditoría `Broadcast.Api`: 0 referencias a `VideohubDriver`/`ITransport`/`Socket` (solo el simulador dev en `DevelopmentSimulationHostedService.cs:39`).

## Capacidades Implementadas
- Dominio (`Broadcast.Core`): incluye `RoutingSalvo`, `SalvoEntry`, `SalvoExecutionResult`.
- Contratos ISP (`Broadcast.Contracts`): `IHttpRestTransport`, `ITallyDisplay`, `IRouterControl`, `IRouterLockControl`, `ISalvoRepository`, `RouterInventoryChangedEvent`.
- Transportes (`Tcp`, `Udp`, `Serial`, `Snmp`, `HttpRest`), codecs puros (`Videohub`, `Swp08`, `TslUmd`, `Snmp`, `NmosJsonCodec`) y drivers dinámicos en `DriverFactory`.
- API + SignalR (`Broadcast.Api`): `/take`, `/outputs/{idx}/lock|unlock`, `/salvos`, `/ack`, `/tallies`, `/history`, `/topology`, `/config`.
- Frontend (`web/`): Matriz XY con candados (`RouterLockControl`), `SalvoPanel`, `TallyDisplayPanel`, `DeviceDetailPanel` (`recharts`), `TopologyView` (`@xyflow/react`) y `DeviceConfigModal`.
- Simuladores (`tools/Broadcast.Simulators`): `Videohub`, `Swp08`, `TslUmd` y `NmosHttpSimulator` (`8010`), `studio-a.json` (4 equipos) y Docker Compose (`--profile simulators`).

## Próximos Pasos Candidatos
1. Hacer commit de la **Fase 3** si el usuario lo confirma.
2. Continuar con **Fase 4** (NMOS WebSocket IS-04 + disconnect) o adelantar **Fase 6** (CI GitHub Actions + perfiles SNMP).
3. Continuar con **Fase 5** (Auth/RBAC + `AuditLog`).
