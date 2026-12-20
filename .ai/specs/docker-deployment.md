# Spec: Despliegue Contenedorizado de BroadcastMonitor

- **Slug**: `docker-deployment`
- **Estado**: `done`
- **Fecha**: `2026-12-20`

## 1. Objetivo y No-Objetivos
- **Objetivo**: Servir la SPA React compilada desde `wwwroot` en `Broadcast.Api` en producción (con fallback SPA sin interceptar rutas `/api/*`), crear `Dockerfile` multi-stage (Node + .NET 10 SDK + ASP.NET 10 runtime), `docker-compose.yml` con volúmenes persistentes para SQLite y perfiles SNMP, `.dockerignore`, actualizar `.gitignore` (`data/`) y documentar arranque local y Docker en `README.md`.
- **No-objetivos**: No incluye proxy inverso TLS/Nginx, CI/CD ni cambios en `Core`, `Contracts`, `Transports`, `Protocols`, `Drivers`, `Infrastructure` o código React.

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | Ninguno. | N/A |
| `Broadcast.Contracts` | Ninguno. | N/A |
| `Broadcast.Transports` | Ninguno. | N/A |
| `Broadcast.Protocols` | Ninguno. | N/A |
| `Broadcast.Drivers` | Ninguno. | N/A |
| `Broadcast.Infrastructure` | Ninguno. | N/A |
| `Broadcast.Api` | Creación automática de directorio padre SQLite si no existe; `UseDefaultFiles`, `UseStaticFiles`, `Map("/api/{**slug}", 404)` y `MapFallbackToFile("index.html")` en producción. | Sí (cero sockets / `ITransport`) |
| `profiles/` | Montado en modo solo lectura (`/app/profiles:ro`) en Compose. | N/A |
| `web/` | Compilado en stage Node del `Dockerfile` y copiado a `wwwroot`. | Sí |
| Raíz | `Dockerfile`, `docker-compose.yml`, `.dockerignore`, `.gitignore`, `README.md`. | N/A |

## 3. Contratos, DTOs o Esquema Declarativo
- Variables de entorno Docker: `ASPNETCORE_ENVIRONMENT=Production`, `ASPNETCORE_URLS=http://+:8080`, `ConnectionStrings__BroadcastDb=Data Source=/app/data/broadcast.db`, `Broadcast__ProfilesDirectory=/app/profiles`, `Retention__Days=30`.
- Volúmenes Compose: `./data:/app/data` (persistencia SQLite) y `./profiles:/app/profiles:ro` (perfiles SNMP sin reconstruir imagen).
- Confirmación de reglas: sin `IDevice` monolítica, sin OIDs SNMP literales en `.cs`, sin sockets ni `ITransport` en `Broadcast.Api`.

## 4. Plan TDD (Red → Green → Refactor)
- [x] **Red**: `ProductionSpaTests` (entorno `Production`, `index.html`, estático, ruta SPA, `/api/health`, `/api/does-not-exist` → `404` y directorio SQLite inexistente).
- [x] **Green**: Actualizar `src/Broadcast.Api/Program.cs` y crear artefactos Docker + `README.md`.
- [x] **Refactor**: 0 warnings, verificar `dotnet build`, `dotnet test` y `npm run build --prefix web`.

## 5. Criterios de Aceptación
- [x] En producción, `GET /`, `GET /assets/*` y rutas SPA devuelven los estáticos o `index.html` con `200 OK`; `GET /api/does-not-exist` devuelve `404`.
- [x] La API crea automáticamente el directorio padre del archivo SQLite cuando no existe.
- [x] `Dockerfile`, `docker-compose.yml` y `.dockerignore` están listos en la raíz y `README.md` documenta ejecución local y Docker.
- [x] `dotnet build`, `dotnet test` y `npm run build --prefix web` terminan con código 0.
