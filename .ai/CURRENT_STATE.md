# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-22
- **Rama / HEAD base**: `master` (`823fa60` — **Tracks A y B** commiteados; **Fase C1 MCR Wall / Kiosk & SLA** completa y verificada, pendiente de commit)
- **Estado general**: **Track A (A1–A3)**, **Track B (B1–B3)**, **Fase C1 (MCR Wall / Kiosk & SLA)**, **VH-1..VH-3**, **Studio Lab (1–4)** y **Signal Flow Topology** están **completos y verificados**.

## Última Verificación Conocida
- `dotnet build -c Release BroadcastMonitor.sln`: **0 advertencias, 0 errores** (9 proyectos). *Nota: `bin/Debug` bloqueado por instancia externa de `Broadcast.Api`.*
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: **234/234 superadas** (0 fallidas, 0 omitidas).
- `npm run build --prefix web`: **exit 0** (`tsc -b && vite build`).
- Auditoría `AGENTS.md`: **0** OIDs SNMP literales (`1.3.6.1`) en `src/**/*.cs`, **0** sockets/`ITransport` en `src/Broadcast.Api/**/*.cs`.

## Capacidades Implementadas Recientemente
- **C1 (Modo MCR Wall / Kiosk y Disponibilidad SLA)**:
  - `Broadcast.Core/AvailabilityMetrics.cs`: `DeviceAvailabilitySummary`, `AvailabilityMetricsReport`, `AvailabilityCalculator` puro (`1h`/`24h`/`7d`, agrupación por `AlarmId` para multi-fila de histórico, recorte de ventana y fusión de intervalos solapados sin doble conteo).
  - `Broadcast.Api/Endpoints/MonitoringEndpoints.cs`: `GET /api/metrics/availability?window=1h|24h|7d` (`Viewer`, `400` ante ventana inválida).
  - `web/src/components/McrWallView.tsx`: modo kiosko a pantalla completa de solo lectura con barra flotante auto-ocultable (5s), atajo `F` (Fullscreen API), `Escape` para salir, presets (`Split Flow + MV`, `Full Topology`, `Alarms + MV`), tarjetas SLA auto-refrescadas y ticker inferior de alarmas críticas/warning en vivo.
  - `TopologyView.tsx` soporta `kioskMode?: boolean`; botón `MCR Wall` en `StatusBar.tsx`.
- **Stack previo**: B1–B3, A1–A3, VH-1..VH-3, SW-P-08, TSL UMD v3.1/v5.0, AMWA NMOS IS-04/05, `Virtual Studio`, `Signal Probe`, `Studio Lab`, 22 fichas de catálogo y 5 perfiles SNMP.

## Próximos Pasos Candidatos
1. Hacer commit atómico de **Fase C1** (`ux-phase1-mcr-wall-kiosk-mode`).
2. Continuar con **C2 (Menú contextual Signal Flow)**, **D1 (Vitest)** o **D2 (Code-Splitting)**.
