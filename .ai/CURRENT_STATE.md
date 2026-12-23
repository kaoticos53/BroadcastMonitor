# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-22
- **Rama / HEAD base**: `master` (`0b7e148` — **Tracks A, B y C1** commiteados; **Fase C2 Menú Contextual Signal Flow** completa y verificada, pendiente de commit)
- **Estado general**: **Track A (A1–A3)**, **Track B (B1–B3)**, **Track C (C1–C2)**, **VH-1..VH-3**, **Studio Lab (1–4)** y **Signal Flow Topology** están **completos y verificados**. Solo falta **Track D (D1 Vitest, D2 Code-Splitting)**.

## Última Verificación Conocida
- Backend .NET (desde C1, sin cambios en C2): `dotnet build -c Release` **0W/0E**, `dotnet test -c Release --no-build` **234/234 superadas**.
- `npm run build --prefix web`: **exit 0** (`tsc -b && vite build`).
- Auditoría `AGENTS.md`: **0** cambios en `src/`, **0** OIDs SNMP literales, **0** sockets en `Broadcast.Api`.

## Capacidades Implementadas Recientemente
- **C2 (Menú Contextual y Acciones Rápidas en `Signal Flow`)**:
  - `web/src/components/TopologyContextMenu.tsx`: menú contextual con clamping de viewport, cierre con `Escape`/click exterior, formulario inline **Rename Label** y helper puro exportado `getVisibleContextActions(target, role)`.
  - Acciones en **puerto**: `Probe Signal` (`Viewer`+), `Trace Port` (`Viewer`+), `Rename Label…` (`Operator`/`Admin`), `Lock (O)` / `Unlock (U)` (`Operator`/`Admin`), `Force Unlock (F)` (`Admin` si `LockedByOther`).
  - Acciones en **nodo**: `Toggle Take Mode` (`Admin`), `Open Internal Setup` (`Viewer`+), `Open Operations` (`Viewer`+).
  - Integrado en `TopologyView.tsx` (deshabilitado en `kioskMode`) y `App.tsx` (`handleSetPortLabelForDevice`, `handleSetTakeModeForDevice`).
- **Stack previo**: C1 (MCR Wall & SLA), B1–B3, A1–A3, VH-1..VH-3, SW-P-08, TSL UMD v3.1/v5.0, AMWA NMOS IS-04/05, `Virtual Studio`, `Signal Probe`, `Studio Lab`, 22 fichas de catálogo y 5 perfiles SNMP.

## Próximos Pasos Candidatos
1. Hacer commit atómico de **Fase C2** (`ux-phase2-topology-quick-context-actions`).
2. Continuar con **Track D**: **D1 (Vitest Frontend Suite)** y **D2 (Code-Splitting Web < 500 kB)**.
