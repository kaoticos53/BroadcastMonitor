# Sesión 2026-12-22 — Commit A2 e Implementación Fase A3 (Snapshots & Drift)

## Objetivo
Hacer commits atómicos de **Fase A2** e implementar `.ai/specs/mcr-phase3-router-snapshots-diff.md` siguiendo SDD + TDD (Red → Green → Refactor) sin tocar `Transports`, `Protocols` ni `Drivers`.

## Cambios Clave
- **Commits A2**: `261e953` (`feat(routing)`) y `084b931` (`docs(specs)`).
- **`Broadcast.Core`**: creado `src/Broadcast.Core/RouterSnapshots.cs` (`RouterRestoreScope`, `RouterSnapshot`, `RouterDiffItem`, `RouterSnapshotDiff`, `RouterRestoreResult`, `RouterSnapshotDiffCalculator`).
- **`Broadcast.Contracts`**: creados `Persistence/IRouterSnapshotRepository.cs` y `IRouterSnapshotService.cs`.
- **`Broadcast.Infrastructure`**: creados `Persistence/RouterSnapshotEntity.cs`, `Persistence/SqliteRouterSnapshotRepository.cs` y `Routing/RouterSnapshotService.cs`; actualizado `AppDbContext.cs`.
- **`Broadcast.Api`**: creado `Endpoints/RouterSnapshotEndpoints.cs` (`GET/POST/DELETE /snapshots`, `/diff`, `/restore` con RBAC y `AuditLogs`), actualizados `ApiDtos.cs` y `Program.cs` (DI + `CREATE TABLE IF NOT EXISTS "RouterSnapshots"`).
- **`web/`**: actualizados `types/broadcast.ts`, `services/apiClient.ts`, `components/VideohubSetupPanel.tsx` (5ª sub-pestaña **Snapshots & Drift**) y `App.tsx`.
- **`tests/Broadcast.Tests`**: creado `RouterSnapshotsTests.cs` (diff puro, SQLite in-memory, restauración selectiva `Labels` vs `All` en `VideohubDriver` y API + RBAC + errores + `AuditLogs`).

## Verificación
- TDD **Red**: `dotnet test -c Release --filter "RouterSnapshotsTests"` → exit `1` (tipos ausentes).
- `dotnet build -c Release BroadcastMonitor.sln`: **0 advertencias, 0 errores**.
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: **206/206 superadas, 0 fallidas, 0 omitidas**.
- `npm run build --prefix web`: **exit 0**.
- Auditoría `AGENTS.md`: `OIDs=0 ApiSockets=0`.

## Siguiente Paso
Hacer commit de **Fase A3** (Track A completo) o continuar con **B3** / **D1** / **D2** de `.ai/specs/evolution-roadmap.md`.
