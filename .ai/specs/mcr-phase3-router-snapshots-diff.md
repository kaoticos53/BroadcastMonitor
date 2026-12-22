# Spec: Fase A3 — Snapshots, Drift Detection y Restauración Selectiva de Matrices

- **Slug**: `mcr-phase3-router-snapshots-diff`
- **Estado**: `draft`
- **Fecha**: `2026-12-22`
- **Roadmap**: [evolution-roadmap.md](evolution-roadmap.md)
- **Depende de**: [vh-phase1-protocol-config-and-simulator.md](vh-phase1-protocol-config-and-simulator.md), [vh-phase2-catalog-presets-and-setup-ui.md](vh-phase2-catalog-presets-and-setup-ui.md)

## 1. Objetivo y No-Objetivos
- **Objetivo**: Permitir capturar snapshots completos de una matriz (`Labels`, `Crosspoints`, `Locks`, `TakeMode`, `SerialPortDirections`), detectar desviaciones (*drift*) comparando el estado vivo contra cualquier snapshot guardado y restaurar selectivamente solo las secciones elegidas.
- **No-objetivos**: No incluye versionado Git ni sincronización externa; los snapshots se almacenan en SQLite local (`RouterSnapshots`).

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | `RouterRestoreScope` (`[Flags]` enum: `Labels`, `Crosspoints`, `Locks`, `TakeMode`, `SerialDirections`, `All`), `RouterSnapshot`, `RouterDiffItem`, `RouterSnapshotDiff`, `RouterRestoreResult` y comparador puro `RouterSnapshotDiffCalculator`. | Sí (cero dependencias externas) |
| `Broadcast.Contracts` | `IRouterSnapshotRepository` y `IRouterSnapshotService`. | Sí (solo `Broadcast.Core`) |
| `Broadcast.Transports` | Ninguno. | N/A |
| `Broadcast.Protocols` | Ninguno. | N/A |
| `Broadcast.Drivers` | Ninguno (reutiliza `IRouterControl`, `IRouterLockControl` e `IRouterConfigurationControl`). | N/A |
| `Broadcast.Infrastructure` | `RouterSnapshotEntity`, `SqliteRouterSnapshotRepository` y `RouterSnapshotService`. | Sí |
| `Broadcast.Api` | `GET/POST/DELETE /api/devices/{id}/snapshots`, `GET /api/devices/{id}/snapshots/{snapId}/diff` (`Viewer`), `POST /api/devices/{id}/snapshots/{snapId}/restore` (`Admin`, `AuditLogs`: `ROUTER_SNAPSHOT_RESTORE`), `CREATE TABLE IF NOT EXISTS` en `Program.cs`. | Sí (cero sockets / `ITransport`) |
| `profiles/` | Ninguno. | N/A |
| `web/` | Nueva sub-pestaña **Snapshots & Drift** dentro de `VideohubSetupPanel.tsx` (crear snapshot, comparar diff verde/amarillo/rojo y restaurar con checkboxes por alcance). | Sí |

## 3. Contratos, DTOs o Esquema Declarativo
- **`RouterSnapshot`**: `{ id, deviceId, name, description?, capturedAt, ports, crosspoints, configuration? }`.
- **`RouterDiffItem`**: `{ category, key, expectedValue, actualValue, changeKind }`.
- **`RestoreRouterSnapshotRequest`**: `{ scope: RouterRestoreScope, forceUnlock?: boolean }`.
- **Confirmación de reglas**: sin `IDevice` monolítica, sin OIDs SNMP literales en `.cs`, sin sockets en `Broadcast.Api`.

## 4. Plan TDD (Red → Green → Refactor)
- [ ] **Red**:
  - `RouterSnapshotDiffCalculatorTests` (puro): sin drift, cambio de etiqueta, crosspoint alterado, lock distinto, `TakeMode` distinto y dirección RS-422 distinta.
  - `SqliteRouterSnapshotRepositoryTests` (SQLite in-memory): CRUD completo y filtro por `deviceId`.
  - `RouterSnapshotServiceTests` (`VideohubDriver` + `FakeTransport`): restauración selectiva solo de `Labels` sin alterar `Crosspoints`, y restauración `All`.
  - `RouterSnapshotsApiTests`: endpoints, `400`/`404`, RBAC (`Viewer` lee/diff, solo `Admin` captura/borra/restaura) y `AuditLogs`.
- [ ] **Green**: implementar `Core` → `Contracts` → `Infrastructure` → `Api` → `web/`.
- [ ] **Refactor**: 0 warnings; ejecutar `dotnet build`, `dotnet test` y `npm run build --prefix web`.

## 5. Criterios de Aceptación
- [ ] El diff identifica con precisión cambios en etiquetas, crosspoints, locks, `Take Mode` y direcciones RS-422.
- [ ] La restauración selectiva respeta estrictamente los flags de `RouterRestoreScope` y solo es accesible a `Admin`.
- [ ] La sub-pestaña **Snapshots & Drift** en `VideohubSetupPanel` funciona contra simulador y hardware real.
- [ ] `dotnet build`, `dotnet test` y `npm run build --prefix web` terminan con código 0.
