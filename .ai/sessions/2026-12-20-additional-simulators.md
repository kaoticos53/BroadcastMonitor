# Sesión 2026-12-20 — Simuladores Adicionales (SW-P-08, TSL UMD y Videohub Configurable)

- **Objetivo**: Añadir simuladores locales para **Pro-Bel SW-P-08** y **TSL UMD (v3.1/v5.0, UDP/TCP)** y parametrizar tamaño (`--inputs`/`--outputs`) en `tools/Broadcast.Simulators`.
- **Spec**: `.ai/specs/additional-simulators.md` (`done`).

## Cambios Clave
- `tools/Broadcast.Simulators/Swp08TcpSimulator.cs`: servidor TCP SW-P-08 (puerto `8910`, `Swp08Codec.Feed`, tallies iniciales, `CrosspointTally` + `ACK`, caída/reanudación).
- `tools/Broadcast.Simulators/TslUmdSimulator.cs`: servidor UDP/TCP TSL UMD (puerto `40001`, v3.1 y v5.0 `DLE/STX`, envío/recepción bidireccional).
- `tools/Broadcast.Simulators/Program.cs`: CLI unificado (`--protocol videohub|swp08|tslumd`, `--port`, `--inputs`, `--outputs`, `--version`, `--transport`) y tecla `[T]` para emitir UMD de prueba.
- `README.md`: ejemplos de arranque para los 3 simuladores.
- `tests/Broadcast.Tests/SimulatorsIntegrationTests.cs`: integración real con `Swp08Driver` (incluyendo índice `16` y caída/reconexión `CONNECTION_LOST`) y `TslUmdDriver` (UDP v3.1 y TCP v5.0 `DLE/STX`).

## Decisiones y Fixes
- `Swp08TcpSimulator` difunde `CrosspointTally` antes de enviar `ACK` para que `Swp08Driver.RouteAsync` devuelva el crosspoint ya actualizado tras recibir `ACK` (misma carrera que Videohub en `FakeTransport`).

## Verificación
- `dotnet build BroadcastMonitor.sln`: **0 advertencias, 0 errores**.
- `dotnet test BroadcastMonitor.sln --no-build`: **89/89 superadas** (0 fallidas, 0 omitidas, 2 s).

## Siguiente Paso
- Hacer commit de los simuladores adicionales si el usuario lo confirma.
