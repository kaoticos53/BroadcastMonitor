# Spec: TWIN-2 — Modo dual `Real` / `Simulated`, orquestación y swap 1:1

- **Slug**: `twin-phase2-dual-mode-device-config-and-orchestrator`
- **Estado**: `draft`
- **Fecha**: `2026-12-23`
- **Roadmap**: [digital-twin-simulators-roadmap.md](digital-twin-simulators-roadmap.md) (Fase 2 de 5)
- **Dependencia**: `TWIN-1`

## 1. Objetivo y No-Objetivos
- **Objetivo**: Permitir que cada equipo en **Manage Devices** opere con el **mismo `DriverType` real** en modo **`Real`** o **`Simulated`**, sin crear equipos paralelos ni perder topología, etiquetas, salvos, snapshots o reglas al cambiar entre hardware físico y simulador:
  1. Ampliar `DeviceConfiguration` (`Broadcast.Core`) con campos opcionales retrocompatibles (`Mode`, `SimulatedHost`, `SimulatedPort`, `SimulatorSettingsJson`).
  2. Asignar determinísticamente endpoints `127.0.10.x` con el **puerto estándar real** mediante `SimulatedEndpointAllocator` cuando el usuario no especifique una IP LAN manual.
  3. Definir `ISimulatorDaemonClient` (`Broadcast.Contracts`) e implementarlo en `HttpSimulatorDaemonClient` (`Broadcast.Infrastructure`) reutilizando `IHttpRestTransport` (**0 sockets en `Broadcast.Api`**).
  4. Hacer que `DriverFactory` resuelva el endpoint efectivo (`SimulatedHost:SimulatedPort` si `Mode == Simulated`, `Host:Port` si `Mode == Real`) instanciando exactamente el **mismo driver real**.
  5. Sincronizar automáticamente el ciclo de vida en `DeviceManagerService` (crear/actualizar/eliminar instancia en el daemon al arrancar, guardar, cambiar modo o borrar).
  6. Exponer `/api/simulators/*` (estado, Wire Log, estado interno, acciones frontales y fallos) con RBAC y `AuditLogs`.
  7. Añadir el selector **Mode (`Real` | `Simulated`)** y los campos de endpoint simulado en `DeviceConfigModal.tsx`.
- **No-objetivos**:
  - No construir todavía la pestaña completa `Simulator Bench` ni los front-panels visuales (`TWIN-4`).
  - No añadir todavía simuladores SNMP/Ember+ (`TWIN-3`), aunque el contrato `ISimulatorDaemonClient` debe soportarlos desde el primer día.
  - No ocultar todavía los drivers *fake* legados del selector (`TWIN-5`).

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | Enum `DeviceOperationMode` (`Real`, `Simulated`); campos opcionales en `DeviceConfiguration`; records de DTO de control de simulador (`SimulatorInstanceStatus`, `WireLogEntry`, `SimulatorFaultCommand`, etc.) si se comparten en dominio puro. | Sí (cero dependencias externas). |
| `Broadcast.Contracts` | Nueva interfaz segregada `ISimulatorDaemonClient` (`GetInstancesAsync`, `EnsureInstanceAsync`, `RemoveInstanceAsync`, `GetWireLogAsync`, `ClearWireLogAsync`, `GetStateAsync`, `ExecuteActionAsync`, `ApplyFaultAsync`). | Sí (solo `Broadcast.Core`). |
| `Broadcast.Transports` | Ninguno. | N/A |
| `Broadcast.Protocols` | Ninguno. | N/A |
| `Broadcast.Drivers` | Ninguno. | N/A |
| `Broadcast.Infrastructure` | `SimulatedEndpointAllocator`, `SimulatorDaemonOptions`, `HttpSimulatorDaemonClient` (sobre `IHttpRestTransport`), columnas nuevas en `DeviceConfigurationEntity` + `DriverFactory` resolviendo endpoint efectivo. | Sí (no introduce sockets nuevos). |
| `Broadcast.Api` | Migración SQLite segura (`PRAGMA table_info` + `ALTER TABLE` literal) en `Program.cs`, orquestación en `DeviceManagerService`, nuevo `SimulatorBenchEndpoints.cs` (`/api/simulators/*`). | Sí (cero sockets/`ITransport` en API). |
| `web/` | Tipos en `src/types/broadcast.ts`, cliente en `src/services/api.ts`, selector `Real` \| `Simulated` y campos `Simulated Host / Port` en `DeviceConfigModal.tsx`. | Sí |
| `tests/Broadcast.Tests` | Tests de asignador, persistencia/migración SQLite, `DriverFactory`, `DeviceManagerService` con `FakeSimulatorDaemonClient`, RBAC en `/api/simulators/*` y Vitest para `DeviceConfigModal`. | Sí |

## 3. Contratos, DTOs o Esquema Declarativo

### 3.1 `DeviceConfiguration` (`Broadcast.Core`)
```csharp
public enum DeviceOperationMode
{
    Real = 0,
    Simulated = 1
}

public sealed record DeviceConfiguration(
    string Id,
    string Name,
    string DriverType,
    string Host,
    int Port,
    bool Enabled = true,
    string? ProfilePath = null,
    string? SettingsJson = null,
    string? BlueprintId = null,
    DeviceOperationMode Mode = DeviceOperationMode.Real,
    string? SimulatedHost = null,
    int? SimulatedPort = null,
    string? SimulatorSettingsJson = null);
```
- Valores por defecto 100 % retrocompatibles con configuraciones existentes en SQLite y tests actuales.

### 3.2 `SimulatedEndpointAllocator` (`Broadcast.Infrastructure`)
- Reserva direcciones `127.0.10.1` .. `127.0.10.254` (saltando las ya usadas por otros `DeviceConfiguration` en modo `Simulated`).
- Usa el puerto estándar del protocolo real (`Videohub`: `9990`, `HyperDeck`: `9993`, `TslUmd`: `40001`, `Nmos`: `8010`, `Swp08`: `8910`, `EmberPlus`: `9000`, `Snmp`: `16100` o `161` si el usuario lo pide explícitamente).
- Si el usuario especifica un `SimulatedHost` manual (p. ej. una IP secundaria de LAN creada con `scripts/lab-net.ps1`), se respeta tal cual.

### 3.3 Endpoints `SimulatorBenchEndpoints` (`Broadcast.Api`)
- `GET /api/simulators` (`Viewer`) — Lista estado del daemon (`available: bool`) e instancias activas cruzadas con `DeviceConfigurations`.
- `GET /api/simulators/{deviceId}/wire-log?sinceSeq=0&limit=100` (`Viewer`)
- `DELETE /api/simulators/{deviceId}/wire-log` (`Operator`, `AuditLogs`: `SIM_WIRELOG_CLEAR`)
- `GET /api/simulators/{deviceId}/state` (`Viewer`)
- `POST /api/simulators/{deviceId}/action` (`Operator`, `AuditLogs`: `SIM_ACTION`)
- `POST /api/simulators/{deviceId}/faults` (`Operator`, `AuditLogs`: `SIM_FAULT`)
- `POST /api/config/devices/{id}/mode` (`Admin`, `AuditLogs`: `CONFIG_MODE_SWITCH`) — Alterna `Real` ↔ `Simulated` en caliente sin modificar ningún otro campo ni relación.
- Si el daemon no está arrancado, `GET /api/simulators` devuelve `200 OK` con `{ available: false, instances: [] }` y los endpoints de mutación devuelven `503 Service Unavailable` con mensaje claro (sin tumbar la API).

### 3.4 Migración SQLite sin pérdida de datos (`Program.cs`)
- `EnsureDeviceConfigModeColumnsExist(AppDbContext)` inspecciona `PRAGMA table_info("DeviceConfigurations")` y añade con `ALTER TABLE` literal (sin warning `EF1002`):
  - `"Mode" INTEGER NOT NULL DEFAULT 0`
  - `"SimulatedHost" TEXT NULL`
  - `"SimulatedPort" INTEGER NULL`
  - `"SimulatorSettingsJson" TEXT NULL`

## 4. Plan TDD (Red → Green → Refactor)
- [ ] **Red** (Backend):
  - `SimulatedEndpointAllocator_AssignsUniqueLoopbackIpsWithStandardPorts`: múltiples Videohub reciben `127.0.10.1:9990`, `127.0.10.2:9990`, y respeta IPs LAN explícitas.
  - `DriverFactory_ModeSimulated_InstantiatesRealDriverTargetingSimulatedEndpoint`: un `Videohub` en modo `Simulated` devuelve un `VideohubDriver` real apuntando a `127.0.10.x:9990` (no `SimulatedVideohubDriver`).
  - `DeviceManagerService_ModeSwitch_ProvisionsAndRemovesDaemonInstance_KeepingId`: al pasar `Simulated` → `Real` llama a `RemoveInstanceAsync` y reconecta al host real manteniendo `Device.Id`.
  - `SimulatorBenchEndpoints_EnforceRbac_HandleDaemonOffline_AndAudit`: `Viewer` lee, `Operator` aplica fallos/acciones con `AuditLogs`, `Admin` cambia modo; daemon caído devuelve `available: false` / `503`.
  - `SqliteMigration_UpgradesLegacyDeviceConfigurationsTable_WithDefaultRealMode`: una BD antigua sin columnas nuevas migra limpiamente con `Mode = Real`.
- [ ] **Red** (Frontend):
  - `DeviceConfigModal.test.tsx`: cambiar `Mode` a `Simulated` muestra los campos `Simulated Host / Port`, preserva el `Real Host / Port` y envía ambos al guardar.
- [ ] **Green**: Implementar los cambios en `Core`, `Contracts`, `Infrastructure`, `Api` y `web/`.
- [ ] **Refactor**: Confirmar **0** sockets en `Broadcast.Api`, **0** warnings, **0** regresiones (`dotnet build -c Release`, `dotnet test -c Release`, `npm test --prefix web`, `npm run build --prefix web`).

## 5. Criterios de Aceptación
- [ ] Crear un `Videohub` en modo `Simulated` levanta una instancia real en el daemon y conecta el **`VideohubDriver` real** por TCP.
- [ ] Cambiar el mismo equipo a modo `Real` solo detiene su simulador y reconecta el driver al `Host:Port` físico, preservando ID, topología, cables, etiquetas, salvos, snapshots y reglas.
- [ ] Soportar entornos **híbridos** (equipos `Real` y `Simulated` coexistiendo).
- [ ] `Broadcast.Api` continúa con `0` referencias a sockets o `ITransport`.
- [ ] `DeviceConfigModal.tsx` permite configurar ambos endpoints y ver qué modo está activo.
