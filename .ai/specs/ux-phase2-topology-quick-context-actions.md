# Spec: Fase C2 — Menú Contextual y Acciones Rápidas en `Signal Flow`

- **Slug**: `ux-phase2-topology-quick-context-actions`
- **Estado**: `draft`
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
- [ ] **Red**: tests de componente (`TopologyContextMenu.test.tsx` con Vitest si D1 está aplicado) comprobando: filtrado por rol RBAC (`Viewer` no ve `Rename`/`Lock`/`Force Unlock`, `Operator` ve `Rename`/`Lock` pero no `Force Unlock`/`Take Mode`, `Admin` ve todas), cierre con `Escape` y ejecución de callbacks.
- [ ] **Green**: implementar `TopologyContextMenu.tsx`, cablear en `TopologyView.tsx` y `App.tsx`, añadir estilos.
- [ ] **Refactor**: limpieza, 0 warnings, verificar `npm run build --prefix web` (y `npm test --prefix web`).

## 5. Criterios de Aceptación
- [ ] Click derecho en un puerto o nodo abre el menú contextual dentro de los límites visibles de la ventana.
- [ ] Renombrar etiqueta, bloquear/desbloquear (`O`/`U`/`F`) y alternar `Take Mode` reflejan el cambio inmediatamente vía SignalR.
- [ ] Los permisos RBAC se respetan visual y funcionalmente para `Viewer`, `Operator` y `Admin`.
- [ ] `npm run build --prefix web` termina con código 0.
