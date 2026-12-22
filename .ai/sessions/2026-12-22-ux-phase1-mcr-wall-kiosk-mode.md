# Sesión 2026-12-22 — Commit B3 + Fase C1 (MCR Wall / Kiosk & SLA)

## Objetivo
1. Commitear atómicamente la **Fase B3** (`proto-phase3-alarm-notifications-correlation`) en `master`.
2. Implementar la **Fase C1** (`ux-phase1-mcr-wall-kiosk-mode`): vista kiosko de solo lectura **MCR Wall** y endpoint de disponibilidad SLA (`1h`/`24h`/`7d`).

## Cambios Clave
- **Commits de Fase B3**:
  - `0d33306` `feat(notifications): add root-cause correlation, anti-flapping, outbound channels, and UI (B3)`
  - `823fa60` `docs(specs): record B3 completion and session memory`
- **Fase C1**:
  - `src/Broadcast.Core/AvailabilityMetrics.cs` (`DeviceAvailabilitySummary`, `AvailabilityMetricsReport`, `AvailabilityCalculator`).
  - `src/Broadcast.Api/Endpoints/MonitoringEndpoints.cs` (`GET /api/metrics/availability?window=1h|24h|7d`, `Viewer`).
  - `tests/Broadcast.Tests/AvailabilityMetricsTests.cs` (6 tests: 100%, 60m/24h = 95.83%, fusión sin doble conteo, multi-fila `AlarmId`, clipping `1h`/`7d`, API + 400 ventana inválida).
  - `web/src/components/McrWallView.tsx` (presets `Split Flow + MV`, `Full Topology`, `Alarms + MV`, barra auto-ocultable, atajo `F`, `Escape`, tarjetas SLA, ticker en vivo).
  - `web/src/{types/broadcast.ts,services/apiClient.ts,components/TopologyView.tsx,components/StatusBar.tsx,App.tsx,styles.css}`.

## Decisiones
- `AvailabilityCalculator` agrupa por `AlarmId` antes de recortar y fusionar intervalos solapados, y evita contar doble dos alarmas críticas concurrentes.
- `TopologyView` añade `kioskMode?: boolean` para reutilizarse en solo lectura sin duplicar lógica de grafo.
- **0 cambios** en `Contracts`/`Transports`/`Protocols`/`Drivers`/`Infrastructure`.

## Verificación
- `dotnet build -c Release BroadcastMonitor.sln`: **0 advertencias, 0 errores**.
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: **234/234 superadas** (0 fallidas, 0 omitidas).
- `npm run build --prefix web`: **exit 0**.
- Auditoría `AGENTS.md`: `OIDs=0 ApiSockets=0`.

## Siguiente Paso
- Hacer commit de **Fase C1** o continuar con **C2**, **D1** o **D2**.
