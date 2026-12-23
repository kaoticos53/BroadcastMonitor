# Spec: Fase C2 — Menú Contextual y Acciones Rápidas en `Signal Flow`

- **Slug**: `ux-phase2-topology-quick-context-actions`
- **Estado**: `done`
- **Fecha**: `2026-12-22`
- **Roadmap**: [evolution-roadmap.md](evolution-roadmap.md)
- **Depende de**: [vh-phase1-protocol-config-and-simulator.md](vh-phase1-protocol-config-and-simulator.md), [vh-phase3-signal-flow-videohub-topology.md](vh-phase3-signal-flow-videohub-topology.md)

## 1. Objetivo y No-Objetivos
- **Objetivo**: Agilizar la operación MCR directamente sobre el diagrama **`Signal Flow Topology`** mediante un menú contextual (*click derecho*) en puertos y nodos: renombrar etiqueta en caliente, bloquear/desbloquear (`O`/`U`/`F`), alternar `Take Mode`, iniciar *Signal Probe* en ese puerto y abrir **`Videohub Internal Setup`** sin abandonar el lienzo.
- **No-objetivos**: No requiere cambios en backend; reutiliza los endpoints existentes de VH-1, `/take`, `/lock`, `/unlock` y `/probe`.

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | Ninguno. | N/A |
| `Broadcast.Contracts` | Ninguno. | N/A |
| `Broadcast.Transports` | Ninguno. | N/A |
| `Broadcast.Protocols` | Ninguno. | N/A |
| `Broadcast.Drivers` | Ninguno. | N/A |
| `Broadcast.Infrastructure` | Ninguno. | N/A |
| `Broadcast.Api` | Ninguno. | N/A |
| `profiles/` | Ninguno. | N/A |
| `web/` | Nuevo `TopologyContextMenu.tsx` (posicionamiento seguro dentro del viewport, cierre con `Esc` o click exterior, diálogo inline de renombrado); integración `onContextMenu` en `TopologyView.tsx` respetando RBAC (`Viewer`/`Operator`/`Admin`); estilos en `styles.css`. | Sí |

## 3. Contratos, DTOs o Esquema Declarativo
- **Acciones por tipo de objetivo**:
  - **Puerto de salida/entrada de Router**: `Probe Signal` (`Viewer`), `Trace Port` (`Viewer`), `Rename Label…` (`Operator`/`Admin`), `Lock (O)` / `Unlock (U)` (`Operator`/`Admin`), `Force Unlock (F)` (`Admin` si `LockedByOther`).
  - **Nodo Videohub**: `Toggle Take Mode` (`Admin`), `Open Internal Setup` (`Viewer`), `Open Operations` (`Viewer`).
- **Confirmación de reglas**: sin cambios en backend ni violaciones de `AGENTS.md`.

## 4. Plan TDD (Red → Green → Refactor)
- [x] **Helper puro RBAC**: `getVisibleContextActions(target, role)` exportado desde `TopologyContextMenu.tsx` para cobertura directa en D1 (Vitest).
- [x] **Green**: implementado `TopologyContextMenu.tsx`, cableado en `TopologyView.tsx` y `App.tsx`, añadidos estilos `.topo-ctx-*`.
- [x] **Refactor**: limpieza y verificación `npm run build --prefix web` (exit 0), 0 cambios en backend.

## 5. Criterios de Aceptación
- [x] Click derecho en un puerto o nodo abre el menú contextual dentro de los límites visibles de la ventana.
- [x] Renombrar etiqueta, bloquear/desbloquear (`O`/`U`/`F`) y alternar `Take Mode` reflejan el cambio inmediatamente y vía SignalR.
- [x] Los permisos RBAC se respetan visual y funcionalmente para `Viewer`, `Operator` y `Admin`.
- [x] `npm run build --prefix web` termina con código 0.
