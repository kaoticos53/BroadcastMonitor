# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-20
- **Rama / HEAD base**: `master` (`8ef61c0` + soporte AMWA NMOS IS-04 v1.3 / IS-05 v1.1 sin commit todavía)
- **Estado general**: Soporte **AMWA NMOS (IS-04 v1.3 Query API + IS-05 v1.1 Connection API)** implementado y verificado siguiendo SDD + TDD, con **0 cambios** en `Broadcast.Api` y `web/`. **114/114 tests en verde**.

## Última Verificación Conocida
- `dotnet build BroadcastMonitor.sln`: **0 advertencias, 0 errores** (9 proyectos).
- `dotnet test BroadcastMonitor.sln --no-build`: **114/114 superadas** (0 fallidas, 0 omitidas, 5 s).
- Auditoría `AGENTS.md`: 0 referencias a `NmosRouterDriver`/`HttpRestTransport`/`ITransport` en `Broadcast.Api`; 0 referencias a `Broadcast.Transports` en `Drivers`/`Protocols`; no existen `_ref/is-04` ni `_ref/is-05`.
- Nota: `web/` no se modificó en esta sesión (último `npm run build` OK en `8ef61c0`).

## Capacidades Implementadas
- Dominio (`Broadcast.Core`), contratos ISP (`Broadcast.Contracts`, incluye `IHttpRestTransport` y `RouterInventoryChangedEvent`).
- Transportes (`Broadcast.Transports`: `Tcp`, `Udp`, `Serial`, `Snmp`, `HttpRest`).
- Codecs puros (`Broadcast.Protocols`: `Videohub`, `Swp08`, `TslUmd`, `Snmp`, `NmosJsonCodec`).
- Drivers (`Broadcast.Drivers`: `Videohub`, `Swp08`, `TslUmd`, `Snmp`, `NmosRouterDriver`, simuladores).
- Infraestructura SQLite + `DriverFactory` dinámico (`"Nmos"` registrado), API + SignalR (`Broadcast.Api`), Frontend React (`web/`).
- Simuladores configurables (`tools/Broadcast.Simulators`, `simulators/*.json`) y Docker Compose (`--profile simulators`).
- Backlog de drivers en `docs/DRIVERS_BACKLOG.md` (`nmos-is04-is05`: `done`).

## Próximos Pasos Candidatos
1. Hacer commit del soporte AMWA NMOS si el usuario lo confirma.
2. Probar `NmosRouterDriver` contra un registry real o el contenedor `rhastie/nmos-cpp`.
3. Añadir vista/panel de tallies UMD (`ITallyDisplay`) en `web/` o soporte de suscripciones WebSocket IS-04.
