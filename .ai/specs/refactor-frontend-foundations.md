# Spec: Modularizar fundamentos frontend (`styles.css`, `types/broadcast.ts`, `apiClient.ts`)

- **Slug**: `refactor-frontend-foundations`
- **Estado**: `done`
- **Fecha**: `2026-12-25`

## 1. Objetivo y No-Objetivos
- **Objetivo**: Dividir los 3 monolitos base del frontend manteniendo 100 % de compatibilidad retroactiva mediante `@import` CSS en orden exacto y barrel re-exports en TypeScript:
  1. `web/src/styles.css` → 9 módulos en `web/src/styles/`.
  2. `web/src/types/broadcast.ts` → 6 módulos acíclicos en `web/src/types/` + barrel.
  3. `web/src/services/apiClient.ts` → `web/src/services/api/httpClient.ts` + 6 módulos `*Api.ts` + fachada `apiClient`.
- **No-objetivos**: No se alteran estilos visuales, nombres de tipos, firmas de métodos, rutas HTTP ni comportamiento en runtime. No se modifica el backend ni los imports existentes en los componentes.

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | Sin cambios | N/A |
| `Broadcast.Contracts` | Sin cambios | N/A |
| `Broadcast.Transports` | Sin cambios | N/A |
| `Broadcast.Protocols` | Sin cambios | N/A |
| `Broadcast.Drivers` | Sin cambios | N/A |
| `Broadcast.Infrastructure` | Sin cambios | N/A |
| `Broadcast.Api` | Sin cambios | N/A |
| `profiles/` | Sin cambios | N/A |
| `web/` | Split de `styles.css`, `types/broadcast.ts` y `services/apiClient.ts` con barrels | Sí |

## 3. Contratos, DTOs o Esquema Declarativo
- `web/src/styles.css` conserva el orden exacto de cascada usando `@import './styles/<modulo>.css';`.
- `web/src/types/broadcast.ts` re-exporta todos los símbolos desde `./core`, `./routing`, `./catalog-and-snmp`, `./topology`, `./automation-and-lab` y `./panels` (DAG estrictamente acíclico).
- `web/src/services/apiClient.ts` re-exporta `API_BASE`, `ApiError`, `getAuthToken`, `setAuthToken` y compone `apiClient` por spread de los 6 módulos `*Api.ts`.

## 4. Plan TDD (Red → Green → Refactor)
- [ ] **Refactor**: dividir CSS por rangos con `depth=0`, tipos en DAG acíclico y API client en módulos de dominio.
- [ ] **Green**: ejecutar `npm run build --prefix web` (`tsc -b && vite build`) y `npm test --prefix web` (`vitest run`).
- [ ] **Cobertura**: verificar conteo exacto de métodos en `apiClient` y tamaño del bundle CSS compilado.

## 5. Criterios de Aceptación
- [ ] Los 9 archivos de `web/src/styles/` están creados y `styles.css` los importa en orden exacto.
- [ ] Los 6 módulos de `web/src/types/` forman un DAG acíclico y `broadcast.ts` los re-exporta todos.
- [ ] `httpClient.ts` y los 6 `*Api.ts` cubren todos los métodos originales de `apiClient` sin duplicados ni omisiones.
- [ ] `npm run build --prefix web` y `npm test --prefix web` finalizan con código de salida 0 (26/26 archivos, 77/77 tests).
