# Plan & Spec: Potencia CAD en Signal Flow Topology (DRC Global + Cableado Auto-Bus)

- **Slug**: `cad-drc-and-autobus`
- **Estado**: `done`
- **Fecha**: `2026-12-24`

## 1. Objetivo y No-Objetivos
- **Objetivo**:
  1. **Design Rule Check (DRC) Global de Planta**: auditoría determinista sobre todas las hojas de topología y sus plantillas para detectar pines de frontera huérfanos, enlaces incompatibles (señal o protocolo), bucles/ausencia de raíz de sincronismo (`Genlock`/`PTP`) y puertos críticos sin conectar (`NC`), con navegación directa al elemento afectado.
  2. **Cableado Multi-Puerto Rápido (Auto-Bus / Patch en Lote)**: asistente modal para conectar `N` puertos consecutivos de un equipo/bloque origen a `N` puertos de un destino en un solo paso, generando `Wire Tags` correlativos y `BusGroupId` compartido.
- **No-objetivos**:
  - No se modifica el enrutado de matrices hardware (crosspoints); Auto-Bus crea enlaces físicos de topología en Signal Flow.
  - No se añade estado de red ni dependencias externas a `Broadcast.Core`.

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | `TopologyDrc.cs` (`DrcSeverity`, `DrcFinding`, `TopologyDrcAnalyzer.Analyze(allLayouts, blueprintsByDevice, deviceConfigs)`). | Sí (solo BCL / Core) |
| `Broadcast.Contracts` | Sin cambios (usa `ITopologyRepository`, `IDeviceCatalogProvider`, `IDeviceRepository`). | Sí |
| `Broadcast.Api` | `GET /api/topology/drc` en `MonitoringEndpoints.cs` (Viewer+) devolviendo `TopologyDrcReport`. | Sí |
| `web/` | `DrcReportDrawer.tsx`, `AutoBusPatchModal.tsx`, `apiClient.getTopologyDrc()`, integración en `TopologyView.tsx`. | Sí |

## 3. Fases de Implementación y Plan TDD
- **Fase 1 — Motor DRC en `Broadcast.Core` + Endpoint `GET /api/topology/drc`**:
  - Tests TDD en `TopologyDrcTests.cs` (pines huérfanos, enlaces incompatibles, ciclo/falta de SPG en `Genlock`/`PTP`, puertos `NC` críticos).
- **Fase 2 — Panel DRC interactivo en `TopologyView.tsx`**:
  - Botón `DRC` en barra superior con contador de errores/avisos; clic en un hallazgo navega a la hoja (`loadTopology`) y selecciona el nodo/cable.
- **Fase 3 — Asistente `Auto-Bus / Patch` en lote (`AutoBusPatchModal.tsx`)**:
  - Selección origen/destino, rango `startIndex + count`, `Wire Tag` correlativo (ej. `0101-HD`), `BusGroupId`, previsualización de compatibilidad por puerto y creación atómica en `edgeMetas`.
  - Tests en `AutoBusPatchModal.test.tsx`.
