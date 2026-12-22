# Sesión 2026-12-22 — Broadcast Lab Fase 1 (Catálogo Declarativo y Protocolos por Puerto)

## Objetivo
Implementar `.ai/specs/lab-phase1-device-catalog-port-protocols.md` siguiendo SDD, TDD y `AGENTS.md`: catálogo declarativo JSON de 10 equipos broadcast, validador puro de compatibilidad de puertos, endpoints REST con RBAC, persistencia opcional `BlueprintId` y soporte visual en `DeviceConfigModal`, `TopologyView` y `TopologyInspector`.

## Cambios Clave
- **Dominio (`Broadcast.Core`)**: `DeviceCatalog.cs` (`PortMediaType`, `DeviceRole`, `ControlTransportKind`, `PortBlueprint`, `OperationDescriptor`, `DeviceBlueprint`, `PortCompatibilityResult`, `PortCompatibilityValidator`) y campo opcional `BlueprintId` en `DeviceConfiguration.cs`.
- **Contratos / Infraestructura**: `IDeviceCatalogProvider.cs`, `DeviceCatalogOptions.cs`, `JsonDeviceCatalogLoader.cs` (slug + protección path traversal), `BlueprintId` en `DeviceConfigurationEntity.cs` y `AppDbContext.cs`.
- **Catálogo (`catalog/`)**: 10 JSON declarativos (`bmd-videohub-16x16`, `probel-sirius-32x32`, `nmos-sdi-ip-gateway`, `tsl-multiviewer-8ch`, `virtual-camera-sdi`, `virtual-playout-server`, `tx-encoder-srt`, `spg-ptp-generator`, `ups-mcr-rfc1628`, `fiber-switch-core`).
- **API (`Broadcast.Api`)**: `CatalogEndpoints.cs` (`GET /api/catalog`, `GET /api/catalog/{id}`, `POST /api/topology/validate-link`), `BlueprintId` en `ConfigEndpoints.cs`/`ApiDtos.cs`, copia de `catalog/**/*.json` en `.csproj`, y `EnsureBlueprintIdColumnExists` sin warning `EF1002` en `Program.cs`. **0 cambios** en `Transports`, `Protocols`, `Drivers`.
- **Frontend (`web/`)**: tipos/API, `utils/portMedia.ts`, selector agrupado + ficha operativa en `DeviceConfigModal.tsx`, badges de medio por puerto + ficha + banner de compatibilidad en `TopologyView.tsx` / `TopologyInspector.tsx`, estilos en `styles.css`.
- **Tests (`tests/Broadcast.Tests`)**: `DeviceCatalogTests.cs` (19 casos entre carga de catálogo, path traversal, matriz de compatibilidad, API, `BlueprintId` y RBAC).

## Verificación
- `dotnet build -c Release BroadcastMonitor.sln`: **0 advertencias, 0 errores**.
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: **156/156 superadas** (0 fallidas, 0 omitidas).
- `npm run build --prefix web`: **exit 0** (`tsc -b && vite build`).
- Auditoría `AGENTS.md`: **0** OIDs SNMP literales, **0** sockets/`ITransport` en `Broadcast.Api`.

## Siguiente Paso
Continuar con **Fase 2** (`.ai/specs/lab-phase2-virtual-hardware-surfaces.md`) o reiniciar `Broadcast.Api` para probar en vivo los endpoints nuevos.
