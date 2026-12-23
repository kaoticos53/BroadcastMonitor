# Spec: Etiquetas Fijas de Puertos y Trazado de Nombre Real Aguas Arriba

- **Slug**: `sig-phase1-port-labels-and-upstream-tracing`
- **Estado**: `done`
- **Fecha**: `2026-12-23`

## 1. Objetivo y No-Objetivos
- **Objetivo**:
  - Permitir asignar nombres fijos persistentes (`FixedLabel`) y modo de etiquetado (`Fixed` | `FollowUpstream`) a cualquier puerto de entrada o salida de cualquier equipo (cámaras, generadores, routers, multiviewers, grabadores, equipos SNMP), no solo a matrices Videohub.
  - Resolver dinámicamente en backend (`Broadcast.Core`) el nombre real de la señal que llega a cada salida o entrada dependiente trazando saltos de topología y crosspoints activos (incluyendo cascadas multi-router), aunque el equipo origen no implemente `ISignalSourceProvider`.
  - Exponer los nombres resueltos en `TopologyLiveStateDto` y propagarlos en tiempo real vía SignalR (`PortLabelChanged`) hacia **Signal Flow Topology**, **Router Matrix Control** (`Mnemonic` | `Traced` | `#`) y **Multiviewer Wall**.
- **No-objetivos**:
  - Mapeo declarativo de métricas SNMP a puertos físicos (cubierto en **SIG-2**).
  - Popover técnico flotante en hover (cubierto en **SIG-3**).
  - Escritura automática de etiquetas hacia hardware que no soporte `IRouterConfigurationControl` (p. ej. SW-P-08 / SNMP).

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | Nuevo `PortLabeling.cs` (`PortLabelMode`, `PortLabelConfig`, `ResolvedPortLabel` y `SignalLabelResolver` puro con guarda de ciclos y precedencia de nombres). | Sí (solo BCL) |
| `Broadcast.Contracts` | `Persistence/IPortLabelRepository.cs` y `Events/PortLabelChangedEvent.cs`. | Sí (solo `Core`) |
| `Broadcast.Transports` | Sin cambios. | N/A |
| `Broadcast.Protocols` | Sin cambios. | N/A |
| `Broadcast.Drivers` | Sin cambios. | N/A |
| `Broadcast.Infrastructure` | `PortLabelEntity`, `DbSet<PortLabelEntity> PortLabels` en `AppDbContext` y `SqlitePortLabelRepository`. | Sí (EF Core SQLite) |
| `Broadcast.Api` | `CREATE TABLE IF NOT EXISTS PortLabels` en `Program.cs`, registro DI, endpoints `/api/devices/{deviceId}/port-labels`, difusión SignalR `PortLabelChanged` y campo opcional `ResolvedPortLabelsByDevice` en `TopologyLiveStateDto`. | Sí (sin sockets ni `ITransport`) |
| `profiles/` | Sin cambios. | N/A |
| `web/` | Tipos TS, cliente API, suscripción SignalR `PortLabelChanged`, soporte en `TopologyView.tsx` + `TopologyContextMenu.tsx`, modo `Traced` en `RouterMatrixPanel.tsx` y preferencia de `EffectiveLabel` en `MultiviewerWallPanel.tsx`. | Sí |

## 3. Contratos, DTOs o Esquema Declarativo

### `Broadcast.Core/PortLabeling.cs`
```csharp
public enum PortLabelMode
{
    Fixed = 0,
    FollowUpstream = 1
}

public sealed record PortLabelConfig(
    string DeviceId,
    RouterPortDirection Direction,
    string Level,
    int PortIndex,
    string? FixedLabel,
    PortLabelMode Mode = PortLabelMode.Fixed,
    DateTimeOffset? UpdatedAt = null);

public sealed record ResolvedPortLabel(
    string DeviceId,
    RouterPortDirection Direction,
    string Level,
    int PortIndex,
    string? FixedLabel,
    string? NativeLabel,
    string? TracedSourceLabel,
    string? TracedSourceDeviceId,
    int? TracedSourcePortIndex,
    PortLabelMode Mode,
    string EffectiveLabel,
    bool IsLostOrImpacted);
```
- **Precedencia de nombre local** (cuando no hay origen trazado o el modo es `Fixed`):
  1. `FixedLabel` (si no es vacío/espacios)
  2. `NativeLabel` (etiqueta reportada por el driver / hardware)
  3. `BlueprintLabel` (ficha `catalog/*.json`)
  4. Fallback `"{IN|OUT} {PortIndex + 1}"`
- **`SignalLabelResolver.ResolveTopologyPortLabels(...)`**:
  - Resuelve multi-salto siguiendo `TopologyLayout.Edges` (solo aristas de señal) y `Crosspoint`s activos de cada router con `HashSet` de visitados (guarda de ciclos).
  - En modo `FollowUpstream`, `EffectiveLabel` adopta `TracedSourceLabel` (o `NO SIGNAL` / `UNROUTED` si el camino está roto o impactado por `SignalPathTracer.ComputeDownstreamImpact`).
  - En modo `Fixed`, `EffectiveLabel` conserva el nombre fijo pero expone `TracedSourceLabel`, `TracedSourceDeviceId` y `TracedSourcePortIndex` para visualización dual (`PGM TX ← CAM 3`).

### `Broadcast.Contracts`
- `IPortLabelRepository`:
  - `GetByDeviceAsync(string deviceId, CancellationToken ct)`
  - `GetAllAsync(CancellationToken ct)`
  - `UpsertAsync(PortLabelConfig config, CancellationToken ct)`
  - `DeleteAsync(string deviceId, RouterPortDirection direction, string level, int portIndex, CancellationToken ct)`
- `PortLabelChangedEvent(string DeviceId, PortLabelConfig? Config, DateTimeOffset OccurredAt, string? DeletedKey = null) : IDomainEvent`

### `Broadcast.Api` (Endpoints & SignalR)
- `GET /api/devices/{deviceId}/port-labels` (`Viewer`) → `PortLabelConfig[]`.
- `PUT /api/devices/{deviceId}/port-labels` (`Operator`) → body `{ direction, level, portIndex, fixedLabel, mode, syncToHardware?: boolean }`:
  - Valida que `fixedLabel` no contenga `\r` ni `\n`.
  - Persiste en SQLite. Si `syncToHardware == true`, `fixedLabel` no es vacío y el driver implementa `IRouterConfigurationControl`, invoca `SetPortLabelAsync`.
  - Registra `AuditLogs` (`PORT_LABEL_UPDATED`) y publica `PortLabelChangedEvent` → SignalR `PortLabelChanged`.
- `DELETE /api/devices/{deviceId}/port-labels?direction=&level=&portIndex=` (`Operator`) → restaura al nombre nativo/catálogo y publica `PortLabelChangedEvent`.
- `TopologyLiveStateDto`: añade propiedad opcional retrocompatible `IReadOnlyDictionary<string, IReadOnlyList<ResolvedPortLabel>>? ResolvedPortLabelsByDevice = null`.

### `web/`
- **`TopologyView.tsx` + `TopologyContextMenu.tsx`**:
  - Acción contextual *Rename* extendida con selector de modo (`Fixed` | `FollowUpstream`) para cualquier puerto (sin exigir `IRouterConfigurationControl`).
  - Visualización dual discreta en salidas/entradas dependientes (`Destino ← Origen real`, con indicador de pérdida cuando `IsLostOrImpacted`).
- **`RouterMatrixPanel.tsx`**:
  - Selector de modo en barra XY ampliado a **`Mnemonic` | `Traced` | `#`**, manteniendo celdas compactas (`24–26 px`).
  - En modo `Traced`, las cabeceras muestran el origen real trazado (`TracedSourceLabel` o `EffectiveLabel`) y mantienen el nombre fijo en el `title` y readout de hover.
- **`MultiviewerWallPanel.tsx`**:
  - Usa `EffectiveLabel` trazado cuando está disponible (fallback al texto UMD/label actual).

### Conformidad con `AGENTS.md`
- Sin `IDevice` monolítica.
- Sin OIDs SNMP literales en `.cs`.
- Sin sockets ni `ITransport` en `Broadcast.Api`.

## 4. Plan TDD (Red → Green → Refactor)
- [ ] **Red**:
  - `SignalLabelResolverTests`: precedencia `FixedLabel > NativeLabel > BlueprintLabel > fallback`; trazado multi-salto en cascada (Fuente → Router A → Router B → Multiviewer); guarda de ciclos; propagación `IsLostOrImpacted` ante fallo raíz o LOS; comportamiento `Fixed` vs `FollowUpstream` (incl. `UNROUTED`).
  - `SqlitePortLabelRepositoryTests`: CRUD en SQLite en memoria y ordenación determinista.
  - `PortLabelApiTests`: RBAC (`Viewer` recibe `403` en `PUT`/`DELETE`, `Operator` `200`), sincronización opcional a `IRouterConfigurationControl` en fake, `AuditLogs` y entrega del evento SignalR `PortLabelChanged`.
  - Vitest en `RouterMatrixPanel.test.tsx`: modo `Traced` renderiza el nombre de origen trazado y preserva enrutado y `title`.
- [ ] **Green**: implementación mínima por capa en orden `Core` → `Contracts` → `Infrastructure` → `Api` → `web/`.
- [ ] **Refactor**: cero duplicación de lógica de etiquetas entre `TopologyView` y `RouterMatrixPanel`, `0 warnings` en compilación .NET y Vite.

## 5. Criterios de Aceptación
- [ ] Cualquier puerto de cualquier equipo (no solo Videohub) puede recibir un alias fijo y modo `Fixed` / `FollowUpstream` persistente tras reiniciar la API.
- [ ] En una cascada multi-router, una salida dependiente muestra automáticamente el nombre real del origen aguas arriba aunque el origen no implemente `ISignalSourceProvider`.
- [ ] `RouterMatrixPanel` ofrece `Mnemonic` | `Traced` | `#` manteniendo el tamaño compacto de `24–26 px`.
- [ ] `dotnet build -c Release BroadcastMonitor.sln`, `dotnet test -c Release BroadcastMonitor.sln --no-build`, `npm test --prefix web` y `npm run build --prefix web` finalizan con código `0`, `0` advertencias y `0` omitidas.
