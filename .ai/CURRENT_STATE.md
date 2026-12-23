# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-23
- **Rama / HEAD base**: `master` (`d8e8c33` + **SIG-1** completo y verificado, pendiente de commit)
- **Estado general**: Roadmap evolución **10/10**, **VH-1..VH-3**, **Studio Lab**, **SIG-1** (etiquetas fijas + trazado aguas arriba) completados. Pendientes **SIG-2** y **SIG-3**.

## Última Verificación Conocida
- `dotnet build -c Release BroadcastMonitor.sln`: **0 advertencias, 0 errores** (9 proyectos).
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: **243/243 superadas** (0 fallidas, 0 omitidas).
- `npm test --prefix web`: **7/7 suites, 19/19 tests superados** (0 fallidos, 0 omitidos).
- `npm run build --prefix web`: **exit 0**, **0 warnings de chunk > 500 kB** (`index-DcruXHLZ.js` = `81.97 kB`).
- Auditoría `AGENTS.md`: **0** OIDs SNMP literales (`1.3.6.1`), **0** sockets en `Broadcast.Api`.

## Cambio Reciente
- **SIG-1 — Etiquetas Fijas de Puertos y Trazado Aguas Arriba (`PortLabeling`)**:
  - `Broadcast.Core/PortLabeling.cs`: `PortLabelMode`, `PortLabelConfig`, `ResolvedPortLabel` y `SignalLabelResolver` puro (precedencia `FixedLabel > NativeLabel > BlueprintLabel > IN/OUT N+1`, cascada multi-router con guarda de ciclos y propagación `NO SIGNAL`/`UNROUTED`).
  - `Broadcast.Contracts` + `Broadcast.Infrastructure`: `IPortLabelRepository`, `PortLabelChangedEvent`, `PortLabelEntity`, `SqlitePortLabelRepository` y tabla `PortLabels`.
  - `Broadcast.Api`: `/api/devices/{id}/port-labels` (`GET`/`PUT`/`DELETE` con RBAC, validación `\r`/`\n`, sync opcional a `IRouterConfigurationControl`, `AuditLogs`), SignalR `PortLabelChanged` y `ResolvedPortLabelsByDevice` en `/api/topology/live-state`.
  - `web/`: `TopologyView` + `TopologyContextMenu` (`Fixed`/`FollowUpstream` en cualquier puerto, tags `← Origen` / `LOS`), `RouterMatrixPanel` (`Mnemonic` \| `Traced` \| `#`) y `MultiviewerWallPanel`.

## Próximos Pasos Candidatos
1. Implementar **SIG-2**: `.ai/specs/sig-phase2-declarative-snmp-port-telemetry.md`.
2. Implementar **SIG-3**: `.ai/specs/sig-phase3-port-technical-hover-popover.md`.
3. Hacer commit de **SIG-1** cuando el usuario lo indique.
