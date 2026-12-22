# Sesión 2026-12-22 — Fase VH-2: Catálogo Videohub, Presets y `VideohubSetupPanel`

## Objetivo
Implementar `.ai/specs/vh-phase2-catalog-presets-and-setup-ui.md` siguiendo SDD + TDD (Red → Green → Refactor) sin tocar `Contracts`, `Transports`, `Protocols`, `Drivers`, `Infrastructure` ni `Api`.

## Cambios Clave
- **`Broadcast.Core`**: ampliado `PortMediaType` (`Sdi6G`, `OpticalSdi`, `UsbVideo`) y `PortCompatibilityValidator` en `src/Broadcast.Core/DeviceCatalog.cs` (`Sdi6G` `Info` con `Sdi3G`/`Sdi12G`, `OpticalSdi` `Warning` contra coaxial SDI, `UsbVideo` `Error` frente a otros medios).
- **`catalog/`**: creadas 10 fichas JSON oficiales (`bmd-videohub-mini-4x2-12g`, `bmd-videohub-mini-6x2-12g`, `bmd-videohub-mini-8x4-12g`, `bmd-videohub-10x10-12g`, `bmd-videohub-20x20-12g`, `bmd-videohub-40x40-12g`, `bmd-videohub-80x80-12g`, `bmd-videohub-120x120-12g`, `bmd-smart-videohub-cleanswitch-12x12`, `bmd-universal-videohub-72`), en UTF-8 sin BOM y validadas con `ConvertFrom-Json`.
- **`tools/Broadcast.Simulators`**: añadidos 9 presets Videohub en `SimulatorPresetCatalog.cs` (manteniendo `videohub-40x40` legacy); `universal-videohub-72` incluye `BNC`/`Optical`, `MonitoringOutputs=2`, `SerialPorts=4` y `SerialPortDirections`.
- **`web/`**:
  - `types/broadcast.ts`, `utils/portMedia.ts`, `services/apiClient.ts`, `hooks/useMonitoringHub.ts` (`RouterConfigurationChanged`).
  - Nuevo `components/VideohubSetupPanel.tsx` con 4 sub-pestañas: Chasis & Estado, Etiquetas Live + CSV, Locks & Force Unlock (`U`/`O`/`L`/`F`), y `Take Mode` & RS-422.
  - Mejorado `components/RouterMatrixPanel.tsx`: niveles `Video`/`Monitoring`/`Serial` (usa entradas `Video` en nivel `Monitoring`), badges `O`/`L` y botón `Force (F)` para `Admin`.
  - Integrado en `App.tsx` y estilos en `styles.css`.
- **`tests/Broadcast.Tests`**: ampliados `DeviceCatalogTests.cs` (10 fichas + 9 casos `PortMediaType`) y `SimulatorProfilesTests.cs` (9 presets + legacy).

## Decisiones
- Los JSON grandes se generaron por script PowerShell en UTF-8 sin BOM y validados con `ConvertFrom-Json` para evitar errores de índices.
- Se compiló y probó con `-c Release` porque una instancia externa de `Broadcast.Api` bloqueaba `bin/Debug`.

## Verificación
- TDD **Red**: `dotnet test -c Release --filter "DeviceCatalogTests|SimulatorProfilesTests"` → exit `1` (enum values ausentes).
- `dotnet build -c Release BroadcastMonitor.sln`: **0 advertencias, 0 errores**.
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: **187/187 superadas, 0 fallidas, 0 omitidas**.
- `npm run build --prefix web`: **exit 0**.
- Auditoría `AGENTS.md`: `OIDs=0 ApiSockets=0`.

## Siguiente Paso
Continuar con **Fase VH-3** (`.ai/specs/vh-phase3-signal-flow-videohub-topology.md`) o hacer commit de **VH-1 + VH-2**.
