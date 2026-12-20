# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-20
- **Rama / HEAD base**: `master` (`73ddc43` + Fase 4 NMOS avanzado sin commit todavía)
- **Estado general**: **Fase 3** confirmada (`73ddc43`) y **Fase 4** (desconexión IS-05 + suscripciones WebSocket IS-04 v1.3 con fallback automático a polling) completada y verificada con **0 advertencias** y **127/127 tests en verde**, con **0 cambios** en `Broadcast.Api` y `web/`.

## Última Verificación Conocida
- `dotnet build BroadcastMonitor.sln`: **0 advertencias, 0 errores** (9 proyectos).
- `dotnet test BroadcastMonitor.sln --no-build`: **127/127 superadas** (0 fallidas, 0 omitidas, 4 s).
- Auditoría: 0 cambios en `Broadcast.Api` y `web/`; 0 referencias a `Broadcast.Transports` en `Broadcast.Drivers.csproj`.

## Capacidades Implementadas
- Dominio (`Broadcast.Core`): incluye `RoutingSalvo`, `SalvoEntry`, `SalvoExecutionResult`.
- Contratos ISP (`Broadcast.Contracts`): `IHttpRestTransport` (incl. `PostAsync`), `IWebSocketConnection`/`IWebSocketClientFactory`, `ITallyDisplay`, `IRouterControl`, `IRouterLockControl`, `ISalvoRepository`, `RouterInventoryChangedEvent`.
- Transportes (`Tcp`, `Udp`, `Serial`, `Snmp`, `HttpRest`, `WebSocketClientFactory`).
- Codecs puros (`Videohub`, `Swp08`, `TslUmd`, `Snmp`, `NmosJsonCodec` con disconnect, suscripciones y *grains*).
- Drivers (`Videohub`, `Swp08`, `TslUmd`, `Snmp`, `NmosRouterDriver` con WS + fallback + disconnect, simuladores).
- API + SignalR (`Broadcast.Api`), Frontend (`web/`: Matriz XY+Lock, `SalvoPanel`, `TallyDisplayPanel`, `DeviceDetailPanel`, `TopologyView`, `DeviceConfigModal`).
- Simuladores (`tools/Broadcast.Simulators`: Videohub, SW-P-08, TSL UMD y `NmosHttpSimulator` `8010`).

## Próximos Pasos Candidatos
1. Hacer commit de la **Fase 4** si el usuario lo confirma.
2. Continuar con **Fase 5** (seguridad/RBAC ligero + `AuditLog` en SQLite).
3. Continuar con **Fase 6** (CI GitHub Actions + perfiles SNMP estándar adicionales).
