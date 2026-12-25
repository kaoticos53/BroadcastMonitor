# CURRENT_STATE.md

- **Última actualización**: 2026-12-25
- **Base en Git**: commit `7aacda2` (`master`, Paso 1 commiteado) + Paso 2 sin commitear.

## Completado recientemente
- **Paso 1 (commiteado en `7aacda2`)**: `MonitoringEndpoints.cs` dividido en 7 módulos `*Endpoints.cs` en `src/Broadcast.Api/Endpoints/`.
- **Paso 2 — Modularización de fundamentos frontend (en working tree)**:
  - `web/src/styles.css`: convertido a manifiesto con 9 `@import` hacia `web/src/styles/{base,router-matrix,topology-core,virtual-studio,devices-and-mcr,simulators,topology-broadcast-cad,intercom-and-catalog,custom-panels}.css` (6.165/6.165 líneas).
  - `web/src/types/broadcast.ts`: convertido a barrel (`export *`) sobre 6 módulos acíclicos en `web/src/types/{core,routing,catalog-and-snmp,topology,automation-and-lab,panels}.ts` (169/169 exports).
  - `web/src/services/apiClient.ts`: convertido a fachada sobre `web/src/services/api/httpClient.ts` y 6 módulos `{devices,routing,topology,catalogAndSnmp,panels,systemAndLab}Api.ts` (114/114 métodos).
  - Spec cerrada: `.ai/specs/refactor-frontend-foundations.md`.

## Siguiente paso
- Commit del Paso 2 (si el usuario lo solicita) y **Paso 3**: descomponer `TopologyView.tsx`, `CustomPanelsView.tsx` y `App.tsx`.

## Verificación reciente
- `npm run build --prefix web`: `tsc -b && vite build` salida 0 (`index-DFWb7sN_.css`: `85.07 kB`, idéntico al previo).
- `npm test --prefix web`: 26/26 archivos, 77/77 tests superados (salida 0).
- Cobertura de símbolos vs `HEAD`: API `114/114`, tipos `169/169`, CSS `6165/6165` (`missing: []`, `extra: []`, salvo `constructor` de `ApiError` en `httpClient.ts`).
