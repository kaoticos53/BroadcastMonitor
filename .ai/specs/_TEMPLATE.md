# Spec: <Título corto>

- **Slug**: `<slug>`
- **Estado**: `draft` | `approved` | `done`
- **Fecha**: `YYYY-MM-DD`

## 1. Objetivo y No-Objetivos
- **Objetivo**: qué problema resuelve.
- **No-objetivos**: qué queda explícitamente fuera de alcance.

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | | Sí / N/A |
| `Broadcast.Contracts` | | Sí / N/A |
| `Broadcast.Transports` | | Sí / N/A |
| `Broadcast.Protocols` | | Sí / N/A |
| `Broadcast.Drivers` | | Sí / N/A |
| `Broadcast.Infrastructure` | | Sí / N/A |
| `Broadcast.Api` | | Sí / N/A |
| `profiles/` | | Sí / N/A |
| `web/` | | Sí / N/A |

## 3. Contratos, DTOs o Esquema Declarativo
- Interfaces, records, endpoints HTTP, eventos SignalR o estructura JSON afectada.
- Confirmar: sin `IDevice` monolítica, sin OIDs SNMP literales en `.cs`, sin sockets en `Broadcast.Api`.

## 4. Plan TDD (Red → Green → Refactor)
- [ ] **Red**: `<NombreTest>` — qué fallo debe reproducir.
- [ ] **Green**: implementación mínima por capa.
- [ ] **Refactor**: limpieza, 0 warnings, verificar `dotnet build`, `dotnet test` (y `npm run build` si toca `web/`).

## 5. Criterios de Aceptación
- [ ] Criterio verificable 1.
- [ ] Criterio verificable 2.
