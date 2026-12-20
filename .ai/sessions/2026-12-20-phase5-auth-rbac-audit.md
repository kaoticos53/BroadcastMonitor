# Sesión 2026-12-20 — Commit Fase 4 y Fase 5 (Auth/RBAC + AuditLog)

## Objetivo
Hacer commit de la Fase 4 (`00521a1`) e implementar la Fase 5: autenticación/RBAC configurable (JWT HS256 puro BCL + API Key), `AuditLogs` en SQLite con retención automática y UI (`LoginModal`, pill de rol/login y pestaña `Audit Log`).

## Cambios clave
- **Git**: Fase 4 confirmada en `master` (`00521a1`).
- **Spec SDD**: `.ai/specs/phase5-auth-rbac-audit.md` (`done`).
- **`Broadcast.Core` / `Broadcast.Contracts`**: `AuditLogEntry.cs` (`UserRole`, `AuditLogEntry`) y `Persistence/IAuditLogRepository.cs`.
- **`Broadcast.Infrastructure`**: `AuditLogEntity`, `AppDbContext.AuditLogs`, `SqliteAuditLogRepository` y purga opcional en `RetentionCleanupService`/`RetentionCleanupResult`.
- **`Broadcast.Api`**: `Security/{AuthOptions,JwtTokenService,BroadcastAuthHandler,AuditLogHelper}.cs`, `Endpoints/AuthEndpoints.cs`, `appsettings.json` (`Auth:Enabled=false`), `Program.cs` (Auth/RBAC + tabla `AuditLogs` + Hub protegido), políticas y auditoría en `MonitoringEndpoints` (`GET /api/audit`) y `ConfigEndpoints`.
- **`web/`**: `apiClient.ts` (Bearer token en `localStorage`), `useMonitoringHub.ts` (`accessTokenFactory`), `LoginModal.tsx`, `AuditLogPanel.tsx`, `StatusBar.tsx`, `App.tsx`, `types/broadcast.ts`, `styles.css`.
- **Tests**: `tests/Broadcast.Tests/SecurityAndAuditTests.cs` (repo + retención, 401/403 por rol, `X-Api-Key`, `AuditLogs` y SignalR `?access_token=`).

## Decisiones
- JWT HS256 implementado solo con BCL (`HMACSHA256`, `FixedTimeEquals`), **0 paquetes NuGet nuevos**.
- `Auth:Enabled=false` por defecto para compatibilidad en desarrollo y tests existentes.
- Registrado **ADR-19** en `.ai/MEMORY.md`.

## Verificación
- **TDD Red**: `dotnet test --filter "FullyQualifiedName~SecurityAndAuditTests"` falló como se esperaba antes de implementar `Broadcast.Api/Security/`.
- **Build .NET**: `dotnet build BroadcastMonitor.sln` → **0 advertencias, 0 errores**.
- **Tests .NET**: `dotnet test BroadcastMonitor.sln --no-build` → **129 superadas, 0 fallidas, 0 omitidas** (4 s).
- **Build Web**: `npm run build --prefix web` → **exit 0** (`tsc -b && vite build`).

## Siguiente paso
Confirmar commit de la Fase 5 y completar **Fase 6** (CI GitHub Actions `.github/workflows/ci.yml` + perfiles SNMP estándar adicionales).
