# Sesión 2026-12-22 — Fase VH-3: Representación Avanzada de Videohub en `Signal Flow Topology`

## Objetivo
Implementar `.ai/specs/vh-phase3-signal-flow-videohub-topology.md` siguiendo SDD + TDD (Red → Green → Refactor) sin tocar `Core`, `Contracts`, `Transports`, `Protocols`, `Drivers` ni `Infrastructure`.

## Cambios Clave
- **`Broadcast.Api`**: añadido `RouterConfigsByDevice` opcional en `TopologyLiveStateDto` (`Models/ApiDtos.cs`) y poblado en `GetTopologyLiveStateAsync` (`Endpoints/MonitoringEndpoints.cs`) para drivers `IRouterConfigurationControl` con fallback a `IMonitoringStateStore`.
- **`web/`**:
  - `types/broadcast.ts`: añadido `routerConfigsByDevice` a `TopologyLiveState`.
  - `utils/topologyLayout.ts`: añadido `inferSignalTypeFromPortMedia(sourceMedia, targetMedia)`.
  - `components/VideohubSetupPanel.tsx`: añadido `id="videohub-setup-panel"` para salto directo.
  - `components/TopologyView.tsx`: handles sin colisiones (`in-N`/`out-N`, `out-mon-N`, `out-ser-N`, `in-aux-N`/`out-aux-N`), agrupación (`Video SDI`, `Monitoring OUT`, `RS-422 Serial`, `Sync / Aux / Power`), barra `All | Connected | Bancos` (`nodrag nopan`) en nodos ≥ 24 puertos manteniendo siempre visibles los puertos conectados, pills `BNC`/`OPT`/`NONE`, `CTRL`/`SLV`/`AUTO`, locks `O`/`L`, chip `Take Mode: ON`, auto-tipado en `onConnect` y alturas de auto-layout sobre puertos visibles.
  - `components/TopologyInspector.tsx`: tarjeta de estado interno Videohub y botón `Open Internal Setup`.
  - `App.tsx` y `styles.css`: fusión de `routerConfigsByDevice` desde `live-state`, scroll a `#videohub-setup-panel` y estilos compactos para bancos, grupos y pills.
- **`tests/Broadcast.Tests`**: añadido `TopologyLiveStateEndpoint_IncludesRouterConfigsByDevice_ForVideohubDrivers` en `TopologyTests.cs`.

## Decisiones
- Se incluyó `portFilterByDevice` en `handleSignature` para que `useUpdateNodeInternals` recalcule cables al cambiar de banco.
- Se mantuvo `NODE_TYPES` a nivel de módulo y `forceColorMode="dark"`.

## Verificación
- TDD **Red**: `dotnet test -c Release --filter "TopologyTests"` → exit `1` (`RouterConfigsByDevice` ausente).
- `dotnet build -c Release BroadcastMonitor.sln`: **0 advertencias, 0 errores**.
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: **188/188 superadas, 0 fallidas, 0 omitidas**.
- `npm run build --prefix web`: **exit 0**.
- Auditoría `AGENTS.md`: `OIDs=0 ApiSockets=0`.

## Siguiente Paso
Hacer commit lógico de **VH-1 + VH-2 + VH-3** (y probar en vivo con `VideohubTcpSimulator` / `Broadcast.Api` reiniciado).
