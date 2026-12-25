# Spec: Reorganizar carpetas por dominio en Backend y Frontend

- **Slug**: `refactor-domain-folders`
- **Estado**: `done`
- **Fecha**: `2026-12-25`

## 1. Objetivo y No-Objetivos
- **Objetivo**: Eliminar carpetas planas sobrecargadas agrupando archivos por subdominio con `git mv`:
  - `src/Broadcast.Core/` → `Devices/`, `Routing/`, `Topology/`, `Telemetry/`, `Panels/`, `System/`.
  - `src/Broadcast.Contracts/` → `Transport/`, `Devices/`, `Routing/`, `Runtime/` (conservando `Events/` y `Persistence/`).
  - `src/Broadcast.Infrastructure/Persistence/` → `Db/`, `Entities/`, `Repositories/`.
  - `web/src/components/` → `topology/`, `operations/`, `routing/`, `devices/`, `config/`, `studio/`, `common/` (conservando `panels/` y `simulators/`).
- **No-objetivos**: No se modifican `namespace`s en C#, lógica de negocio, contratos HTTP, estilos CSS ni comportamiento funcional.

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | Solo reorganización de carpetas (mismo namespace `Broadcast.Core`) | Sí |
| `Broadcast.Contracts` | Solo reorganización de carpetas (mismo namespace `Broadcast.Contracts`) | Sí |
| `Broadcast.Transports` | Sin cambios | N/A |
| `Broadcast.Protocols` | Sin cambios | N/A |
| `Broadcast.Drivers` | Sin cambios | N/A |
| `Broadcast.Infrastructure` | Solo reorganización en `Persistence/{Db,Entities,Repositories}` | Sí |
| `Broadcast.Api` | Sin cambios | N/A |
| `profiles/` | Sin cambios | N/A |
| `web/` | Movimiento de 47 archivos de `web/src/components/` a 7 subcarpetas y actualización determinista de imports relativos | Sí |

## 3. Contratos, DTOs o Esquema Declarativo
- Ningún contrato público ni `namespace` cambia.
- Proyectos `.csproj` son SDK-style puro y no requieren edición.

## 4. Plan TDD (Red → Green → Refactor)
- [ ] **Refactor**: ejecutar `git mv` en backend y frontend + reescritura determinista de imports TS/TSX (incluyendo `import('...')` y `vi.mock('...')`).
- [ ] **Green**: verificar `dotnet build BroadcastMonitor.sln`, `dotnet test BroadcastMonitor.sln --no-build`, `npm run build --prefix web` y `npm test --prefix web`.

## 5. Criterios de Aceptación
- [ ] Cero `.cs` sueltos en la raíz de `Broadcast.Core`, `Broadcast.Contracts` y `Broadcast.Infrastructure/Persistence`.
- [ ] Cero archivos sueltos en la raíz de `web/src/components/`.
- [ ] `dotnet build` (`0` advertencias, `0` errores) y `dotnet test` (`299/299`) con salida `0`.
- [ ] `npm run build --prefix web` y `npm test --prefix web` (**26/26 archivos, 77/77 tests**) con salida `0`.
