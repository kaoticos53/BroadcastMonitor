# Sesión 2026-12-20 — Despliegue Contenedorizado (Docker + SPA en `wwwroot`)

- **Objetivo**: Servir React compilado desde `wwwroot` en `Broadcast.Api` en producción, crear `Dockerfile` multi-stage, `docker-compose.yml`, `.dockerignore` y actualizar `README.md` y `.gitignore`.
- **Spec**: `.ai/specs/docker-deployment.md` (`done`).

## Cambios Clave
- `src/Broadcast.Api/Program.cs`: `EnsureSqliteDirectoryExists` (vía `SqliteConnectionStringBuilder`) y pipeline estático/SPA en `!IsDevelopment()` (`UseDefaultFiles`, `UseStaticFiles`, `Map("/api/{**slug}", 404)`, `MapFallbackToFile("index.html")`).
- `Dockerfile`: multi-stage (`node:22-alpine` → `mcr.microsoft.com/dotnet/sdk:10.0` → `mcr.microsoft.com/dotnet/aspnet:10.0`), copiando `web/dist` a `/app/wwwroot` y exponiendo `8080`.
- `docker-compose.yml`: puerto `8080:8080`, `ConnectionStrings__BroadcastDb=Data Source=/app/data/broadcast.db`, `Broadcast__ProfilesDirectory=/app/profiles`, `Retention__Days=30`, volúmenes `./data:/app/data` y `./profiles:/app/profiles:ro`.
- `.dockerignore`, `.gitignore` (`data/`) y `README.md` (arranque local + Docker Compose).
- `tests/Broadcast.Tests/ProductionSpaTests.cs`: valida entorno `Production`, estáticos, fallback SPA, `/api/health`, `/api/does-not-exist` (`404`) y creación automática del directorio SQLite.

## Decisiones
- **ADR-11**: Fallback SPA tras `Map("/api/{**slug}", 404)` para que rutas API inexistentes no devuelvan `index.html`. Sin `healthcheck` basado en `curl`/`wget` en Compose porque el runtime ASP.NET no los incluye.

## Verificación
- `dotnet build BroadcastMonitor.sln`: **0 advertencias, 0 errores**.
- `dotnet test BroadcastMonitor.sln --no-build`: **77/77 superadas** (0 fallidas, 0 omitidas).
- `npm run build --prefix web`: **exit 0** (`tsc -b && vite build`).
- Auditoría: **0** sockets/`ITransport`/`1.3.6.1` en `Broadcast.Api`.

## Siguiente Paso
- Hacer commit de los cambios y probar `docker compose up -d --build` en un host con Docker.
