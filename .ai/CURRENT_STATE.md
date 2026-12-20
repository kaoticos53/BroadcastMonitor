# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-20
- **Rama / HEAD base**: `master` (`ffbc7db` + Fase 1 integración `ITallyDisplay`, `RouterInventoryChanged` y defaults UI sin commit todavía)
- **Estado general**: **Fase 1** del plan (huecos de integración) completada y verificada con **0 advertencias**, **116/116 tests en verde** y `npm run build` en verde.

## Última Verificación Conocida
- `dotnet build BroadcastMonitor.sln`: **0 advertencias, 0 errores** (9 proyectos).
- `dotnet test BroadcastMonitor.sln --no-build`: **116/116 superadas** (0 fallidas, 0 omitidas, 4 s).
- `npm run build --prefix web`: **exit 0** (`tsc -b && vite build`, solo 2 avisos benignos `/*#__PURE__*/` de Rollup en `@microsoft/signalr`).
- Auditoría `AGENTS.md`: 0 referencias a `TslUmdDriver`/`NmosRouterDriver`/`ITransport`/`TcpClient`/`UdpClient`/`Socket` en `Broadcast.Api`.

## Capacidades Implementadas
- Dominio (`Broadcast.Core`), contratos ISP (`Broadcast.Contracts`, incluye `IHttpRestTransport`, `ITallyDisplay` y `RouterInventoryChangedEvent`).
- Transportes (`Tcp`, `Udp`, `Serial`, `Snmp`, `HttpRest`) y codecs puros (`Videohub`, `Swp08`, `TslUmd`, `Snmp`, `NmosJsonCodec`).
- Drivers (`Videohub`, `Swp08`, `TslUmd`, `Snmp`, `NmosRouterDriver`, simuladores) registrados dinámicamente en `DriverFactory`.
- API + SignalR (`Broadcast.Api`): endpoints `/take`, `/ack`, `/tallies`, `/history`, `/topology`, `/config`, y difusión SignalR de `TallyChanged` y `RouterInventoryChanged`.
- Frontend (`web/`): Matriz XY (`RouterMatrixPanel`), `TallyDisplayPanel`, `DeviceDetailPanel` (`recharts`), `TopologyView` (`@xyflow/react`) y `DeviceConfigModal` con puertos y hints de `SettingsJson` para todos los drivers.
- Simuladores (`tools/Broadcast.Simulators`, `simulators/*.json`) y Docker Compose (`--profile simulators`).
- Backlog de drivers en `docs/DRIVERS_BACKLOG.md` (`nmos-is04-is05`: `done`).

## Próximos Pasos Candidatos
1. Hacer commit de la **Fase 1** si el usuario lo confirma.
2. Continuar con la **Fase 2** (`NmosHttpSimulator` + perfil Docker Compose).
3. Continuar con Fases 3–6 (Lock/Unlock + Salvos MCR, NMOS WebSocket/disconnect, Auth/RBAC + AuditLog, CI/CD + perfiles SNMP).
