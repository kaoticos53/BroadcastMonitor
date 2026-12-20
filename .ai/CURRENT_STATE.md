# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-20
- **Rama / HEAD base**: `master` (`1cf8d4b` + Fase 2 `NmosHttpSimulator` sin commit todavía)
- **Estado general**: **Fase 1** confirmada (`1cf8d4b`) y **Fase 2** (`NmosHttpSimulator` sobre `TcpListener`, perfil `nmos-studio-ip.json`, preset `nmos-st2110`, escenario `studio-a.json` 4 equipos y puerto `8010` en Docker Compose) completada y verificada con **0 advertencias** y **118/118 tests en verde**.

## Última Verificación Conocida
- `dotnet build BroadcastMonitor.sln`: **0 advertencias, 0 errores** (9 proyectos).
- `dotnet test BroadcastMonitor.sln --no-build`: **118/118 superadas** (0 fallidas, 0 omitidas, 4 s).
- `Broadcast.Simulators.csproj`: solo referencia `Broadcast.Protocols.csproj` (0 cambios en `src/`).
- Nota: `web/` no se modificó en esta fase (último `npm run build` OK en `1cf8d4b`).

## Capacidades Implementadas
- Dominio (`Broadcast.Core`), contratos ISP (`IHttpRestTransport`, `ITallyDisplay`, `IRouterControl`, `RouterInventoryChangedEvent`).
- Transportes (`Tcp`, `Udp`, `Serial`, `Snmp`, `HttpRest`) y codecs puros (`Videohub`, `Swp08`, `TslUmd`, `Snmp`, `NmosJsonCodec`).
- Drivers (`Videohub`, `Swp08`, `TslUmd`, `Snmp`, `NmosRouterDriver`, simuladores) registrados dinámicamente en `DriverFactory`.
- API + SignalR (`Broadcast.Api`): `/take`, `/ack`, `/tallies`, `/history`, `/topology`, `/config`, y eventos `TallyChanged` / `RouterInventoryChanged`.
- Frontend (`web/`): Matriz XY, `TallyDisplayPanel`, `DeviceDetailPanel` (`recharts`), `TopologyView` (`@xyflow/react`) y `DeviceConfigModal`.
- Simuladores (`tools/Broadcast.Simulators`): `Videohub`, `Swp08`, `TslUmd` y `NmosHttpSimulator` (`8010`), `simulators/*.json`, `studio-a.json` (4 equipos) y Docker Compose (`--profile simulators`).
- Backlog de drivers en `docs/DRIVERS_BACKLOG.md` (`nmos-is04-is05`: `done`).

## Próximos Pasos Candidatos
1. Hacer commit de la **Fase 2** si el usuario lo confirma.
2. Continuar con **Fase 3** (`IRouterLockControl` + *Salvos* MCR) o adelantar **Fase 6** (CI GitHub Actions).
3. Continuar con **Fase 4** (NMOS WebSocket IS-04 + disconnect) y **Fase 5** (Auth/RBAC + `AuditLog`).
