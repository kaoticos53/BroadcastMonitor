# Sesión 2026-12-20 — Fase 1: `ITallyDisplay` API/UI, `RouterInventoryChanged` y defaults en modal

## Objetivo
Cerrar los tres huecos de integración entre backend y frontend: endpoints/panel para `ITallyDisplay` (TSL UMD), difusión SignalR y suscripción React de `RouterInventoryChanged` + `TallyChanged`, y puertos/placeholders por defecto en `DeviceConfigModal.tsx`.

## Cambios clave
- **Spec SDD**: `.ai/specs/phase1-tally-ui-inventory-sync.md` (`done`).
- **`Broadcast.Api`**:
  - `Models/ApiDtos.cs`: `SendUmdRequest`.
  - `Hubs/MonitoringHub.cs` + `Services/EventBusBridgeService.cs`: difusión de `RouterInventoryChanged`.
  - `Endpoints/MonitoringEndpoints.cs`: `GET/POST /api/devices/{deviceId}/tallies` operando solo sobre `ITallyDisplay`.
- **`web/`**:
  - `types/broadcast.ts`, `services/apiClient.ts`, `hooks/useMonitoringHub.ts`: tipos, métodos REST y handlers SignalR (`TallyChanged`, `RouterInventoryChanged`).
  - `components/TallyDisplayPanel.tsx` + `styles.css`: panel UMD con envío y tabla de tallies en vivo.
  - `App.tsx`: estado `talliesByDevice`, carga inicial, `handleSendTally` y refresco de puertos en vivo.
  - `components/DeviceConfigModal.tsx`: `DEFAULT_PORTS`, `SETTINGS_PLACEHOLDERS` y `FALLBACK_DRIVERS` para `Swp08`, `TslUmd` y `Nmos`.
- **Tests**: `tests/Broadcast.Tests/TallyAndInventoryApiTests.cs` (2 tests de integración HTTP + SignalR).

## Decisiones
- Mantenida la segregación ISP: `Broadcast.Api` y `web/` solo dependen de `ITallyDisplay` y de la capacidad `"TallyDisplay"`.
- Registrado **ADR-15** en `.ai/MEMORY.md`.

## Verificación
- **TDD Red**: `dotnet test --filter "FullyQualifiedName~TallyAndInventoryApiTests"` falló por ausencia esperada de `SendUmdRequest` y `MonitoringHubEvents.RouterInventoryChanged`.
- **Build .NET**: `dotnet build BroadcastMonitor.sln` → **0 advertencias, 0 errores**.
- **Tests .NET**: `dotnet test BroadcastMonitor.sln --no-build` → **116 superadas, 0 fallidas, 0 omitidas** (4 s).
- **Build Web**: `npm run build --prefix web` → **exit 0** (`tsc -b && vite build`).
- **Auditoría**: 0 referencias a `TslUmdDriver`/`NmosRouterDriver`/`ITransport`/`TcpClient`/`UdpClient`/`Socket` en `Broadcast.Api`.

## Siguiente paso
Confirmar commit de la Fase 1 y continuar con la **Fase 2** (`NmosHttpSimulator` + perfil Docker Compose).
