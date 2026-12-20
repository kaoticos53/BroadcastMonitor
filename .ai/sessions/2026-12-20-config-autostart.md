# Sesión 2026-12-20 — Persistencia de Configuración y Auto-Arranque

## Objetivo
Implementar `AppDbContext` (`DeviceConfigurations`), `IDriverFactory`/`DriverFactory`, `DeviceManagerService` con hot-reload, endpoints `/api/config/*`, modal de administración en `web/` y pruebas TDD/integración.

## Cambios Clave
- Spec SDD: `.ai/specs/device-config-autostart.md` (`done`).
- `Broadcast.Core`: `DeviceConfiguration`.
- `Broadcast.Contracts`: `IDriverFactory`, `IDeviceManager`, `IDeviceConfigurationRepository`.
- `Broadcast.Infrastructure`: `AppDbContext` (base de `BroadcastDbContext`), `DeviceConfigurationEntity`, `SqliteDeviceConfigurationRepository`, `DriverFactory` (soporta `Videohub`, `SnmpGeneric`, simulados y registros futuros vía DI; bloquea path traversal en `ProfilePath`).
- `Broadcast.Api`: `DeviceManagerService` (auto-arranque y alta/edición/deshabilitación/borrado en caliente), `ConfigEndpoints` (`/api/config/devices`, `/api/config/profiles`, `/api/config/drivers`), copia de `profiles/*.json` al output y `CREATE TABLE IF NOT EXISTS "DeviceConfigurations"` idempotente.
- `Broadcast.Api`: corregida carrera de enumeración en `DevelopmentSimulationHostedService.StopAsync` (snapshot bajo lock).
- `web/`: `DeviceConfigModal.tsx`, tipos y cliente API para `/api/config/*`, botón `Manage` en `DeviceList`.
- Tests: `DeviceConfigurationPersistenceTests`, `DriverFactoryTests` (TDD Red → Green), `ConfigApiIntegrationTests`.

## Decisiones
- Ver ADR-06 en `.ai/MEMORY.md`.

## Verificación
- `dotnet build BroadcastMonitor.sln`: 0 advertencias, 0 errores.
- `dotnet test BroadcastMonitor.sln --no-build`: 58/58 superadas.
- `npm run build --prefix web`: OK (`tsc -b && vite build`).
- Auditoría OIDs (`1.3.6.1`) en `.cs`: 0 coincidencias; aislamiento `Broadcast.Api`: 0 sockets/`ITransport`.

## Siguiente Paso
Hacer commit de los cambios si el usuario lo confirma.
