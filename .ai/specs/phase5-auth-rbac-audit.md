# Spec: Seguridad, Roles (RBAC ligero) y Registro de Auditoría

- **Slug**: `phase5-auth-rbac-audit`
- **Estado**: `done`
- **Fecha**: `2026-12-20`

## 1. Objetivo y No-Objetivos
- **Objetivo**: Proteger las operaciones críticas (`Take`, `Lock`, `ACK`, `Salvo`, `Tally`, `/api/config/*`, `topology`) mediante autenticación/RBAC configurable (JWT HS256 puro BCL + API Key, desactivable por defecto en dev con `Auth:Enabled=false`) y registrar trazabilidad operativa en SQLite (`AuditLogs`) con purga automática en `RetentionCleanupService`.
- **No-objetivos**:
  - Sin paquetes NuGet nuevos (JWT HS256 implementado directamente con `HMACSHA256` de la BCL).
  - Sin IdP externo (OAuth/OIDC/LDAP) ni gestión dinámica de usuarios en DB en esta fase.

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | `AuditLogEntry.cs` (`UserRole`, `AuditLogEntry`). | Sí (cero dependencias) |
| `Broadcast.Contracts` | `Persistence/IAuditLogRepository.cs`. | Sí (solo `Broadcast.Core`) |
| `Broadcast.Transports` | Sin cambios. | Sí |
| `Broadcast.Protocols` | Sin cambios. | Sí |
| `Broadcast.Drivers` | Sin cambios. | Sí |
| `Broadcast.Infrastructure` | `AuditLogEntity`, `AppDbContext.AuditLogs`, `SqliteAuditLogRepository`, purga opcional de `AuditLogs` en `RetentionCleanupService` y `RetentionCleanupResult`. | Sí |
| `Broadcast.Api` | `Security/{AuthOptions,JwtTokenService,BroadcastAuthHandler}.cs`, `Endpoints/AuthEndpoints.cs`, `GET /api/audit`, políticas RBAC (`Viewer`/`Operator`/`Admin`) y registro de auditoría en `MonitoringEndpoints`/`ConfigEndpoints`. | Sí |
| `web/` | Auth token en `apiClient.ts`, `accessTokenFactory` en `useMonitoringHub.ts`, `LoginModal.tsx`, `AuditLogPanel.tsx`, pill de rol/login en `StatusBar.tsx` e integración en `App.tsx`. | Sí |

## 3. Contratos, DTOs o Esquema Declarativo
- Roles jerárquicos: `Viewer` (lectura + SignalR + `/api/audit`), `Operator` (`+ take/lock/unlock/tally/command/ack/salvos execute`), `Admin` (`+ /api/config/*, /api/devices POST/DELETE, /api/salvos CRUD, /api/topology PUT`).
- Auth opcional (`Auth:Enabled=false` por defecto → identidad `"anonymous"` con rol `"Admin"` para mantener compatibilidad total en desarrollo y tests existentes).
- `POST /api/auth/login`, `GET /api/auth/me`, `GET /api/audit?action=&actor=&limit=100`.
- `X-Api-Key` y `?access_token=` (SignalR).
- Confirmar: sin `IDevice` monolítica, sin OIDs SNMP literales en `.cs`, sin sockets/`ITransport` en `Broadcast.Api`.

## 4. Plan TDD (Red → Green → Refactor)
- [x] **Red**: `SecurityAndAuditTests` (repo SQLite + retención, 401/403 por rol, `X-Api-Key`, `AuditLogs` poblados, SignalR con `?access_token=`).
- [x] **Green**: `AuthOptions`, `JwtTokenService`, `BroadcastAuthHandler`, `AuthEndpoints`, RBAC + auditoría en `MonitoringEndpoints`/`ConfigEndpoints`.
- [x] **Green**: `LoginModal.tsx`, `AuditLogPanel.tsx`, `StatusBar.tsx`, `App.tsx`.
- [x] **Refactor**: 0 advertencias, `dotnet build`, `dotnet test`, `npm run build`.

## 5. Criterios de Aceptación
- [x] Con `Auth:Enabled=true`: `401` sin credenciales, `403` por rol insuficiente, `200`/`201` con rol adecuado y `X-Api-Key`.
- [x] Acciones de operación/configuración quedan registradas en `AuditLogs` con `Actor` y `Role` exactos.
- [x] SignalR acepta `?access_token=` válido y rechaza conexiones sin token.
- [x] `dotnet build`, `dotnet test` y `npm run build` finalizan con código 0.
