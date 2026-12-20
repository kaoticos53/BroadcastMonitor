# Spec: Persistencia de Configuración y Arranque Automático de Dispositivos

- **Slug**: `device-config-autostart`
- **Estado**: `done`
- **Fecha**: `2026-12-20`

## 1. Objetivo y No-Objetivos
- **Objetivo**: persistir configuraciones reales de equipos en SQLite (`DeviceConfigurations`), instanciar drivers dinámicamente vía `IDriverFactory` y gestionar su ciclo de vida (arranque automático y cambios en caliente) mediante `DeviceManagerService`, con endpoints CRUD `/api/config/*` y modal de administración en `web/`.
- **No-objetivos**: autenticación/RBAC, descubrimiento automático en red (mDNS/LLDP) o edición de perfiles JSON desde la UI.

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | `DeviceConfiguration` (record puro) | Sí |
| `Broadcast.Contracts` | `IDriverFactory`, `IDeviceManager`, `Persistence/IDeviceConfigurationRepository` | Sí |
| `Broadcast.Transports` | Sin cambios | N/A |
| `Broadcast.Protocols` | Sin cambios | N/A |
| `Broadcast.Drivers` | Sin cambios (reutiliza `VideohubDriver`, `SnmpGenericDriver`, simulados) | N/A |
| `Broadcast.Infrastructure` | `AppDbContext` (base de `BroadcastDbContext`), `DeviceConfigurationEntity`, `SqliteDeviceConfigurationRepository`, `DriverFactory` | Sí |
| `Broadcast.Api` | `DeviceManagerService`, `ConfigEndpoints`, DTOs, copia de `profiles/*.json` al output, registro DI en `Program.cs` | Sí (sin sockets ni `ITransport`) |
| `profiles/` | Sin cambios (solo lectura) | Sí |
| `web/` | `DeviceConfigModal.tsx`, tipos y cliente API para `/api/config/*` | Sí |

## 3. Contratos, DTOs y Esquema SQLite
- **`DeviceConfiguration`**: `Id`, `Name`, `DriverType`, `Host`, `Port`, `Enabled`, `ProfilePath?`, `SettingsJson?`.
- **Tabla `DeviceConfigurations`** en `AppDbContext` (índice en `Enabled`).
- **Endpoints**:
  - `GET /api/config/devices`, `POST /api/config/devices`, `PUT /api/config/devices/{id}`, `DELETE /api/config/devices/{id}`.
  - `GET /api/config/profiles` (lista `*.json` de `/profiles/`).
  - `GET /api/config/drivers` (tipos registrados en `IDriverFactory`).
- **Seguridad**: `DriverFactory` valida que `ProfilePath` permanezca dentro de `ProfilesDirectory` (sin path traversal). Cero OIDs literales en `.cs`.

## 4. Plan TDD (Red → Green → Refactor)
- [ ] **Red**: `DeviceConfigurationPersistenceTests` (CRUD SQLite en memoria + filtro `enabledOnly`).
- [ ] **Red**: `DriverFactoryTests` (`Videohub`, `SnmpGeneric`, driver futuro registrado dinámicamente, rechazo de tipo desconocido y path traversal).
- [ ] **Green**: `AppDbContext`, `SqliteDeviceConfigurationRepository`, `DriverFactory`, `DeviceManagerService`, `ConfigEndpoints`.
- [ ] **Green**: `ConfigApiIntegrationTests` (endpoints `/api/config/*`, hot add/update/disable/delete, auto-arranque desde SQLite).
- [ ] **Refactor**: `0 warnings`, `dotnet build`, `dotnet test`, `npm run build`.

## 5. Criterios de Aceptación
- [ ] `DeviceConfigurations` persiste y filtra dispositivos habilitados en SQLite.
- [ ] `DriverFactory` instancia `VideohubDriver`, `SnmpGenericDriver` y drivers futuros sin hardcodear en `Program.cs`.
- [ ] `DeviceManagerService` auto-arranca dispositivos habilitados y aplica alta/edición/deshabilitación/borrado en caliente.
- [ ] `GET /api/config/profiles` enumera los perfiles JSON en `/profiles/`.
- [ ] Modal en `web/` permite crear, editar y borrar dispositivos eligiendo driver y perfil SNMP.
- [ ] `dotnet build`, `dotnet test` y `npm run build --prefix web` terminan con código 0.
