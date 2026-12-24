# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-24
- **Rama / HEAD base**: `master` (`5ea7667` + **PRTP Intercom**, **Catalog Editor & CAD Export**, **DRC Global & Auto-Bus**, **SNMP MIB Importer + Biblioteca `/mibs`**, **Equipos Multi-Protocolo** listos para commit)
- **Estado general**: Todas las capacidades solicitadas completadas y verificadas.

## Última Verificación Conocida
- `dotnet build -c Release BroadcastMonitor.sln`: **0 advertencias, 0 errores**.
- `dotnet test -c Release BroadcastMonitor.sln --no-build --filter MultiProtocolDeviceTests`: **2/2 superadas** (`MibParserAndApiTests`: **3/3 superadas**).
- `npm test --prefix web`: **22/22 archivos, 64/64 tests superados**.
- `npm run build --prefix web`: **exit 0**, `0` chunks > 500 kB.
- Auditoría `AGENTS.md`: `0` OIDs literales de equipos en `src/`, `0` sockets en `Broadcast.Api`/`Broadcast.Protocols`.

## Cambios Recientes (Multi-Protocolo + Protocolos por Puerto)
- **`Broadcast.Contracts` / `Broadcast.Infrastructure` / `Broadcast.Api`**: `IDriverFactory.CreateAuxiliarySnmpDriver`, `DriverFactory.CreateAuxiliarySnmpDriver` (`snmpPort`, `snmpCommunity`) y ciclo de vida en `DeviceManagerService` ejecutando el driver principal de control + `SnmpGenericDriver` auxiliar bajo el mismo `Device.Id`.
- **`web/`**: `DeviceConfigModal.tsx` muestra **SNMP Status / Alarms Profile (opcional) + `Importar MIB…`** en todos los equipos de protocolo y permite activar **múltiples protocolos simultáneos en puertos Ethernet** (o protocolo único en serie) guardados en `settingsJson.portProtocols`.

## Próximos Pasos
1. En `Manage Devices`, configurar un equipo con su driver de control (p. ej. `Videohub` o `Prtp`) y asignarle su perfil `.mib` en **SNMP Status / Alarms Profile** y los protocolos activos de cada puerto Ethernet/Serie.
