# Sesión 2026-12-23 — Fase SIG-1: Etiquetas Fijas y Trazado Aguas Arriba

## Objetivo
Implementar `.ai/specs/sig-phase1-port-labels-and-upstream-tracing.md` siguiendo SDD + TDD y las reglas de `AGENTS.md`.

## Cambios Clave
- **`Broadcast.Core/PortLabeling.cs`**: añadidos `PortLabelMode` (`Fixed` | `FollowUpstream`), `PortLabelConfig`, `ResolvedPortLabel` y `SignalLabelResolver` puro con niveles canónicos (`Video`/`Monitoring`/`Serial`/`Audio`), precedencia `FixedLabel > NativeLabel > BlueprintLabel > IN/OUT N+1`, trazado multi-salto por crosspoints/enlaces con guarda de ciclos y propagación de `NO SIGNAL`/`UNROUTED`.
- **`Broadcast.Contracts` + `Broadcast.Infrastructure`**: `IPortLabelRepository`, `PortLabelChangedEvent`, `PortLabelEntity`, `SqlitePortLabelRepository` y `DbSet<PortLabelEntity> PortLabels` en `AppDbContext`.
- **`Broadcast.Api`**: tabla `PortLabels` en `Program.cs`, DI de `IPortLabelRepository`, `GET/PUT/DELETE /api/devices/{deviceId}/port-labels` (RBAC `Viewer`/`Operator`, validación `\r`/`\n`, sync opcional a `IRouterConfigurationControl`, `AuditLogs`), SignalR `PortLabelChanged` y `ResolvedPortLabelsByDevice` en `GET /api/topology/live-state`.
- **`web/`**: tipos TS, `apiClient`, hook SignalR `PortLabelChanged`, `App.tsx`, selector `Fixed`/`FollowUpstream` en `TopologyContextMenu`, etiquetas duales `← Origen` / `LOS` en `TopologyView`, modo **`Mnemonic` | `Traced` | `#`** en `RouterMatrixPanel` y preferencia de `EffectiveLabel` en `MultiviewerWallPanel`.
- **Tests**: `SignalLabelResolverTests.cs`, `SqlitePortLabelRepositoryTests.cs`, `PortLabelApiTests.cs`, más nuevos casos en `RouterMatrixPanel.test.tsx` y `TopologyContextMenu.test.tsx`.

## Decisiones
- Normalización canónica de niveles (`Video`/`Monitoring`/`Serial`/`Audio`) en `SignalLabelResolver.NormalizeLevel` para preservar capitalización consistente en DTOs y claves SQLite.
- `onConfigurePortLabel` opcional en `TopologyContextMenu` para mantener compatibilidad total con la firma previa `onRenameLabel(target, nextLabel)`.

## Verificación
- `dotnet build -c Release BroadcastMonitor.sln`: **0 advertencias, 0 errores**.
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: **243/243 superadas** (0 fallidas, 0 omitidas).
- `npm test --prefix web`: **7/7 suites, 19/19 tests superados**.
- `npm run build --prefix web`: **exit 0**, `index-DcruXHLZ.js` = `81.97 kB`, 0 warnings > 500 kB.
- Auditoría `AGENTS.md`: `OIDs=0 ApiSockets=0`.

## Siguiente Paso
- Hacer commit de **SIG-1** y/o continuar con **SIG-2** (`.ai/specs/sig-phase2-declarative-snmp-port-telemetry.md`).
