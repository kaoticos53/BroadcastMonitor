# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-23
- **Rama / HEAD base**: `master` (`7ebf434` — **Tracks A, B y C** commiteados; **Fase D1 Vitest Frontend** completa y verificada, pendiente de commit)
- **Estado general**: **9 de 10 fases** del roadmap de evolución (**A1–A3, B1–B3, C1–C2, D1**) están **completas y verificadas**. Solo resta **D2 (Code-Splitting Web < 500 kB)**.

## Última Verificación Conocida
- Backend .NET (desde C1, sin cambios en C2/D1): `dotnet build -c Release` **0W/0E**, `dotnet test -c Release --no-build` **234/234 superadas**.
- `npm test --prefix web`: **6/6 suites, 13/13 tests superados** (0 fallidos, 0 omitidos).
- `npm run build --prefix web`: **exit 0** (`tsc -b && vite build`, bundle actual `1,171.81 kB` → objetivo de **D2**).
- Auditoría `AGENTS.md`: **0** cambios en `src/`, **0** OIDs SNMP literales, **0** sockets en `Broadcast.Api`.

## Capacidades Implementadas Recientemente
- **D1 (Suite de Tests Frontend `Vitest` + Testing Library + CI)**:
  - `web/vitest.config.ts`, `web/src/test/setup.ts`, scripts `test` / `test:watch` en `web/package.json` y devDependencies (`vitest@^3`, `@testing-library/react@^16`, `@testing-library/jest-dom@^6`, `@testing-library/user-event@^14`, `jsdom@^26`).
  - 6 suites en `web/src/`: `portMedia.test.ts`, `topologyLayout.test.ts`, `signalPath.test.ts`, `RouterMatrixPanel.test.tsx`, `VideohubSetupPanel.test.tsx` y `TopologyContextMenu.test.tsx`.
  - Paso `npm test --prefix web` añadido en `.github/workflows/ci.yml`.
- **Stack previo**: C1–C2, B1–B3, A1–A3, VH-1..VH-3, SW-P-08, TSL UMD v3.1/v5.0, AMWA NMOS IS-04/05, `Virtual Studio`, `Signal Probe`, `Studio Lab`, 22 fichas de catálogo y 5 perfiles SNMP.

## Próximos Pasos Candidatos
1. Hacer commit atómico de **Fase D1** (`qual-phase1-frontend-vitest-suite`).
2. Implementar la última fase del roadmap: **D2 (Code-Splitting Web < 500 kB)** en `.ai/specs/qual-phase2-web-code-splitting-perf.md`.
