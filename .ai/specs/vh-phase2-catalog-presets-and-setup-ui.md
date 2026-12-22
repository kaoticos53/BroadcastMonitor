# Spec: Fase VH-2 — Catálogo Completo Videohub, Presets de Simulador y Panel "Videohub Internal Setup"

- **Slug**: `vh-phase2-catalog-presets-and-setup-ui`
- **Estado**: `done`
- **Fecha**: `2026-12-22`
- **Roadmap**: [videohub-roadmap.md](videohub-roadmap.md)
- **Depende de**: [vh-phase1-protocol-config-and-simulator.md](vh-phase1-protocol-config-and-simulator.md)

## 1. Objetivo y No-Objetivos
- **Objetivo**: Incorporar toda la gama oficial de matrices **Blackmagic Videohub** (`Mini 12G 4×2/6×2/8×4`, `10×10 / 20×20 / 40×40 / 80×80 / 120×120 12G`, `Smart Videohub CleanSwitch 12×12` y `Universal Videohub 72`) en `catalog/` y en `SimulatorPresetCatalog`, ampliar `PortMediaType` con `Sdi6G`, `OpticalSdi` y `UsbVideo`, y construir la UI **`VideohubSetupPanel.tsx`** (análoga a *Blackmagic Videohub Setup*) junto con mejoras multi-nivel y `Force Unlock (F)` en `RouterMatrixPanel.tsx`.
- **No-objetivos**: No modifica `Broadcast.Transports`, `Broadcast.Protocols` ni `Broadcast.Drivers`. No incluye todavía agrupación/paginación por bancos en `Signal Flow` (Fase VH-3).

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | Ampliar `PortMediaType` (`Sdi6G`, `OpticalSdi`, `UsbVideo`) y actualizar reglas puras de `PortCompatibilityValidator`. | Sí (cero dependencias externas) |
| `Broadcast.Contracts` | Ninguno. | N/A |
| `Broadcast.Transports` | Ninguno. | N/A |
| `Broadcast.Protocols` | Ninguno. | N/A |
| `Broadcast.Drivers` | Ninguno. | N/A |
| `Broadcast.Infrastructure` | Ninguno. | N/A |
| `Broadcast.Api` | Ninguno (reutiliza `CatalogEndpoints` y endpoints de VH-1). | N/A |
| `catalog/` | 10 fichas JSON oficiales de la serie Videohub con sus conectores exactos (12G/6G-SDI, Optical, Monitoring, RS-422, Genlock, AC PSU A/B, USB-C). | N/A |
| `tools/Broadcast.Simulators` | Nuevos presets en `SimulatorPresetCatalog` (`videohub-mini-4x2-12g`, `videohub-mini-8x4-12g`, `videohub-10x10-12g`, `videohub-20x20-12g`, `videohub-40x40-12g`, `videohub-80x80-12g`, `videohub-120x120-12g`, `videohub-cleanswitch-12x12`, `universal-videohub-72`). | Sí (solo `Broadcast.Protocols`) |
| `web/` | Tipos/API/SignalR (`RouterConfigurationChanged`), `utils/portMedia.ts`, nuevo `VideohubSetupPanel.tsx` (4 sub-pestañas: Chasis/Estado, Etiquetas en vivo + CSV, Bloqueos/`Force Unlock`, `Take Mode` & RS-422), mejoras multi-nivel (`Video`/`Monitoring`/`Serial`) en `RouterMatrixPanel.tsx`. | Sí |

## 3. Contratos, DTOs o Esquema Declarativo
- **Nuevos valores de `PortMediaType`**:
  - `Sdi6G`: matrices CleanSwitch 12×12 6G-SDI (compatible `Info` con `Sdi3G`/`Sdi12G`).
  - `OpticalSdi`: tarjetas de fibra óptica en Universal Videohub (incompatible `Warning` con SDI coaxial eléctrico → sugerir conversor/transceptor Óptico↔SDI).
  - `UsbVideo`: salida USB-C Webcam en Videohub Mini 12G (incompatible `Error` con SDI/Audio/Power).
- **Fichas `catalog/` de la serie Videohub**:
  - `bmd-videohub-mini-4x2-12g.json` (⅓ RU, 4×2 12G-SDI, Ref IN, USB-C, CleanSwitch)
  - `bmd-videohub-mini-6x2-12g.json` (½ RU, 6×2 12G-SDI, Loop Out, Ref IN, USB-C)
  - `bmd-videohub-mini-8x4-12g.json` (⅔ RU, 8×4 12G-SDI, Loop Out, Ref IN, USB-C, CleanSwitch)
  - `bmd-videohub-10x10-12g.json` (1 RU, 10×10 12G-SDI, Ref IN/Loop, 1× AC)
  - `bmd-videohub-20x20-12g.json` (1 RU, 20×20 12G-SDI, Ref IN/Loop, 1× AC)
  - `bmd-videohub-40x40-12g.json` (2 RU, 40×40 12G-SDI, Ref IN/Loop, 2× AC redundante)
  - `bmd-videohub-80x80-12g.json` (4 RU, 80×80 12G-SDI, 2× Ref redundante, 2× AC)
  - `bmd-videohub-120x120-12g.json` (4 RU, 120×120 12G-SDI, Ref IN/Loop, 2× AC)
  - `bmd-smart-videohub-cleanswitch-12x12.json` (1 RU, 12×12 6G-SDI, CleanSwitch)
  - `bmd-universal-videohub-72.json` (5 RU, BNC + Optical Fiber + Monitoring + RS-422)
- **Sub-pestañas de `VideohubSetupPanel.tsx`**:
  1. **Chasis & Estado**: factor de forma RU, `Model name`, `Protocol version`, `Friendly name`, estado de puertos `BNC`/`Optical`/`None`, badges Ref/PSU.
  2. **Etiquetas (Live + CSV)**: edición en caliente por nivel (`Input`, `Output`, `MonitoringOutput`, `SerialPort`), filtro rápido, importación/exportación CSV.
  3. **Locks & Force Unlock**: diferenciación visual `Unlocked (U)` / `Owned (O)` / `Locked by other (L)` + botón `Force Unlock (F)` visible solo para rol `Admin`.
  4. **Avanzado (`Take Mode` & RS-422)**: toggle `Take Mode` (global o por salida) y selector de dirección `control` / `slave` / `auto` por puerto RS-422.
- **Confirmación de reglas**: sin `IDevice` monolítica, sin OIDs SNMP literales en `.cs`, sin sockets ni `ITransport` en `Broadcast.Api`.

## 4. Plan TDD (Red → Green → Refactor)
- [x] **Red**:
  - Ampliar `tests/Broadcast.Tests/DeviceCatalogTests.cs`: verificar las 10 nuevas fichas Videohub y compatibilidad de `Sdi6G`, `OpticalSdi` y `UsbVideo`.
  - Ampliar `tests/Broadcast.Tests/SimulatorProfilesTests.cs`: verificar todos los nuevos presets de `SimulatorPresetCatalog`.
- [x] **Green**: implementar `Core` → `catalog/` → `Simulators` → `web/`.
- [x] **Refactor**: 0 warnings; ejecutar `dotnet build`, `dotnet test` y `npm run build --prefix web`.

## 5. Criterios de Aceptación
- [x] Toda la serie oficial Videohub aparece en el selector de catálogo de `DeviceConfigModal` con sus puertos, protocolos y guía.
- [x] `SimulatorPresetCatalog` permite arrancar cualquiera de los modelos con un solo `--preset`.
- [x] `VideohubSetupPanel` permite ver el estado del chasis, renombrar etiquetas (individual o vía CSV), cambiar `Take Mode`, direcciones RS-422 y ejecutar `Force Unlock` (Admin) tanto contra hardware real como contra el simulador.
- [x] `RouterMatrixPanel` permite cambiar entre niveles `Video`, `Monitoring` y `Serial` y distingue visualmente locks `Owned (O)` vs `Locked (L)`.
- [x] `dotnet build`, `dotnet test` y `npm run build --prefix web` terminan con código 0.
