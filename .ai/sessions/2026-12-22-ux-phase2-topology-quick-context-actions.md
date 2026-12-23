# Sesión 2026-12-22 — Commit C1 + Fase C2 (Menú Contextual Signal Flow)

## Objetivo
1. Commitear atómicamente la **Fase C1** (`ux-phase1-mcr-wall-kiosk-mode`) en `master`.
2. Implementar la **Fase C2** (`ux-phase2-topology-quick-context-actions`): menú contextual RBAC (*click derecho*) en puertos y nodos de `Signal Flow Topology`.

## Cambios Clave
- **Commits de Fase C1**:
  - `ce8b975` `feat(mcr-wall): add read-only MCR Wall kiosk view and SLA availability metrics (C1)`
  - `0b7e148` `docs(specs): record C1 completion and session memory`
- **Fase C2 (solo `web/`)**:
  - `web/src/components/TopologyContextMenu.tsx` (nuevo: `getVisibleContextActions`, clamping, `Escape`/click exterior, formulario inline Rename Label).
  - `web/src/components/TopologyView.tsx` (`onContextMenu` en puertos con `preventDefault`/`stopPropagation`, `onNodeContextMenu` en nodos, deshabilitado en `kioskMode`, acciones `probeTopologyPoint`/`trace`/`rename`/`lock`/`unlock`/`force-unlock`/`toggle-take-mode`).
  - `web/src/App.tsx` (`handleSetPortLabelForDevice`, `handleSetTakeModeForDevice`).
  - `web/src/styles.css` (estilos `.topo-ctx-*`).

## Decisiones
- Reutilizado `apiClient.probeTopologyPoint` existente; **0 cambios** en backend.
- `getVisibleContextActions(target, role)` exportado como función pura para facilitar su verificación unitaria con Vitest en D1.

## Verificación
- `npm run build --prefix web`: **exit 0** (`tsc -b && vite build`).
- `git diff --stat src/`: vacío (0 cambios en backend).

## Siguiente Paso
- Hacer commit de **Fase C2** y continuar con **Track D** (`D1 Vitest`, `D2 Code-Splitting`).
