# Sesión 2026-12-23 — Protocolo Kroma/AEQ PRTP y Panel Virtual de Intercom

## Objetivo
Implementar el protocolo propietario abierto/reverse-engineered Kroma/AEQ PRTP (`Kroma-PRTP-legacy` / `prtp-bridge`) como un driver de equipo estándar (`Prtp`) con simulador Twin, ficha de catálogo y Panel Virtual interactivo con audio en vivo.

## Cambios Clave
- **Core / Contracts**: `src/Broadcast.Core/Intercom.cs`, `src/Broadcast.Contracts/IIntercomPanelControl.cs`, `src/Broadcast.Contracts/Events/IntercomStateChangedEvent.cs`, `IMonitoringStateStore.GetIntercomState`.
- **Protocols (puros)**: `src/Broadcast.Protocols/Prtp/K711AudioCodec.cs` (tabla K.711 12-bit @ 8333 Hz), `PrtpModels.cs`, `PrtpCodec.cs` (CRC-8 `0x8D`, byte-stuffing `0xFE`/`0xFF`, tramas 268 B).
- **Drivers / Infrastructure / Api**: `src/Broadcast.Drivers/Prtp/PrtpIntercomDriver.cs`, registro `"Prtp"` en `DriverFactory.cs` y `SimulatedEndpointAllocator.cs`, `InMemoryMonitoringStateStore.cs`, `MonitoringHub.cs`, `EventBusBridgeService.cs`, `IntercomEndpoints.cs` + `app.UseWebSockets()` en `Program.cs`.
- **Simulators & Catalog**: `tools/Broadcast.Simulators/PrtpUdpSimulator.cs`, preset `kroma-tp5024` en `SimulatorPresetCatalog.cs`, `catalog/kroma-prtp-intercom.json`.
- **Frontend (`web/`)**: `IntercomPanelView.tsx` (teclas PTT/Latch, LEDs verde/rojo fijos y parpadeantes, medidor RX dBFS, Web Audio API por WebSocket), `IntercomPanelView.test.tsx`, `useMonitoringHub.ts`, `apiClient.ts`, `DeviceConfigModal.tsx`, `App.tsx`, `VirtualStudioView.tsx`, `styles.css`.
- **Tests**: `tests/Broadcast.Tests/PrtpProtocolAndDriverTests.cs`.

## Decisiones
- Se mantiene `Broadcast.Protocols` 100 % puro y `Broadcast.Api` sin sockets (solo WebSocket hacia `IIntercomPanelControl.SubscribeAudioAsync`).
- `K711AudioCodec.EncodeFromPcm16(0)` devuelve `0x80` (`-8` en 16-bit) para evitar el salto a `+512` del tramo positivo `0x7F`.

## Verificación
- `dotnet build -c Release BroadcastMonitor.sln`: 0 advertencias, 0 errores.
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: suite completa en verde.
- `npm test --prefix web`: 17/17 archivos, 55/55 tests superados.
- `npm run build --prefix web`: exit 0, 0 chunks > 500 kB.

## Siguiente Paso
- Añadir un dispositivo `Prtp` desde el catálogo (`Kroma / AEQ TP5024 Intercom Panel (PRTP)`) en modo Twin o Real para operar el panel virtual y escuchar el audio en vivo.
