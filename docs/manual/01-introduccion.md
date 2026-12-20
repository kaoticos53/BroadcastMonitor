# Capítulo 1 — Introducción y Arquitectura

**BroadcastMonitor** es una plataforma modular de control y monitorización en tiempo real para entornos broadcast (salas técnicas, MCR y laboratorios IP/SDI). Permite operar y supervisar desde una única interfaz web:

- Matrices de vídeo/audio **SDI** mediante **Blackmagic Videohub** y **Pro-Bel SW-P-08**.
- Flujos **IP SMPTE ST 2110** mediante **AMWA NMOS (IS-04 v1.3 / IS-05 v1.1)**.
- Indicadores de señalización **Tally / UMD** mediante **TSL UMD (v3.1 y v5.0)**.
- Servidores, SAI/UPS, switches de red y hardware genérico mediante **SNMP v1/v2c** basado en perfiles JSON declarativos (sin OIDs literales en código C#).
- Dispositivos simulados integrados (`SimulatedRouter`, `SimulatedTelemetry`) y un laboratorio externo de simuladores (`tools/Broadcast.Simulators`).

---

## 1.1 Arquitectura Clean Architecture en 7 proyectos

El backend está desarrollado en **.NET 10 / C#** y se divide estrictamente en 7 proyectos bajo `src/`, más las pruebas unitarias y de integración en `tests/Broadcast.Tests` y el frontend React 19 + TypeScript + Vite en `web/`. Ninguna capa puede invertir el sentido de las dependencias ni saltarse su responsabilidad.

| Proyecto | Responsabilidad exclusiva | Dependencias permitidas |
| :--- | :--- | :--- |
| `Broadcast.Core` | Exclusivamente `record`s y `enum`s canónicos del dominio. Cero E/S, red o paquetes externos. | Ninguna (solo BCL de .NET) |
| `Broadcast.Contracts` | Interfaces segregadas por capacidad (ISP), eventos de dominio y contratos de persistencia. | `Broadcast.Core` |
| `Broadcast.Transports` | Movimiento de bytes y conexiones (`TcpTransport`, `UdpTransport`, `SerialTransport`, `SnmpTransport`, `HttpRestTransport`, `WebSocketClientFactory`) con timeouts, `CancellationToken` y reconexión exponencial. | `Broadcast.Core`, `Broadcast.Contracts`, `Lextm.SharpSnmpLib` (`12.5.11`), `System.IO.Ports` (`11.0.1`) |
| `Broadcast.Protocols` | Codecs puros y sin estado de red (`VideohubCodec`, `Swp08Codec`, `TslUmdCodec`, `NmosJsonCodec`, `SnmpProfileParser`), 100 % testeables con bytes o texto en memoria. | `Broadcast.Core`, `Broadcast.Contracts` |
| `Broadcast.Drivers` | Ensambla transporte + codec y traduce al dominio canónico. Implementa `IDeviceDriver` más solo las capacidades reales del equipo. | `Broadcast.Core`, `Broadcast.Contracts`, `Broadcast.Protocols` |
| `Broadcast.Infrastructure` | `InMemoryEventBus` (`System.Threading.Channels`), `PollingScheduler`, `DriverFactory`, `InMemoryDeviceRegistry`, `TelemetryRecorderService`, `RetentionCleanupService` y persistencia EF Core + SQLite. | `Broadcast.Core`, `Broadcast.Contracts`, `Broadcast.Transports`, `Broadcast.Drivers`, EF Core SQLite (`10.0.*`) |
| `Broadcast.Api` | Composición DI, Minimal APIs REST, `MonitoringHub` (SignalR), `EventBusBridgeService`, `DeviceManagerService` y seguridad JWT/API Key. Nunca abre sockets ni usa `ITransport`. | `Broadcast.Core`, `Broadcast.Contracts`, `Broadcast.Infrastructure` (y registro DI de `Transports`/`Protocols`/`Drivers`) |

---

## 1.2 Flujo de datos y arquitectura

Toda la telemetría, alarmas, cambios de crosspoint, inventario dinámico y tallies fluyen desde el hardware hacia la interfaz de usuario pasando por `IEventBus` (`InMemoryEventBus`), mientras que las acciones de control siguen el camino inverso a través de contratos segregados (`IRouterControl`, `IRouterLockControl`, `ITallyDisplay`, `IAlarmSource`).

```mermaid
flowchart LR
    HW["Equipo Broadcast (TCP / UDP / HTTP / WS / SNMP)"]
    TR["Broadcast.Transports (Bytes, timeouts, reconexion)"]
    PR["Broadcast.Protocols (Codecs puros)"]
    DR["Broadcast.Drivers (Dominio canonico + ISP)"]
    EB["IEventBus (System.Threading.Channels)"]
    BR["EventBusBridgeService + TelemetryRecorderService"]
    DB["SQLite (EF Core)"]
    HUB["SignalR MonitoringHub (/hubs/monitoring)"]
    WEB["Frontend React + TypeScript (Vite)"]

    HW --> TR
    TR --> PR
    PR --> DR
    DR --> EB
    EB --> BR
    BR --> DB
    BR --> HUB
    HUB --> WEB
    WEB -. "REST API /api/*" .-> DR
```

---

## 1.3 Capacidades segregadas (Principio ISP)

En `BroadcastMonitor` está **prohibido** utilizar una interfaz monolítica `IDevice`. Cada driver implementa `IDeviceDriver` más únicamente las interfaces de capacidad que realmente soporta su protocolo. El registro en memoria (`InMemoryDeviceRegistry`) resuelve automáticamente la lista de capacidades expuestas al frontend:

| Capacidad reportada | Interfaz en `Broadcast.Contracts` | Qué habilita en API y UI |
| :--- | :--- | :--- |
| `TelemetryProvider` | `ITelemetryProvider` | Sondeo bajo demanda (`GET /api/devices/{id}/parameters?refresh=true`), `ParametersPanel` y gráficas en `DeviceDetailPanel`. |
| `AlarmSource` | `IAlarmSource` | Publicación y reconocimiento de alarmas en el driver (`AlarmConsole`). |
| `RouterControl` | `IRouterControl` | Puertos, crosspoints, `Take` (`/api/devices/{id}/take` y `/crosspoints/route`), `RouterMatrixPanel` y salvos. |
| `RouterLockControl` | `IRouterLockControl` | Bloqueo y desbloqueo de salidas (`POST /api/devices/{id}/outputs/{index}/lock` y `/unlock`) en `RouterMatrixPanel`. |
| `TallyDisplay` | `ITallyDisplay` | Lectura y envío de textos/tallies UMD (`GET/POST /api/devices/{id}/tallies`) en `TallyDisplayPanel`. |

> **Nota de diseño**: tanto `Broadcast.Api` como `web/` deciden qué botones y paneles mostrar consultando estas capacidades, nunca haciendo comprobaciones por tipo concreto (`if (device is ...)`).

---

## 1.4 Entidades canónicas del dominio (`Broadcast.Core`)

Los tipos base definidos en `Broadcast.Core` son inmutables (`record` / `enum`) y sirven de lenguaje común entre todas las capas:

- **Equipos y estado**: `Device`, `DeviceConfiguration`, `ConnectionState` (`Disconnected`, `Connecting`, `Connected`, `Reconnecting`, `Faulted`).
- **Telemetría y comandos**: `Parameter`, `Command`.
- **Alarmas**: `Alarm`, `AlarmSeverity` (`Ok`, `Warning`, `Critical`, `Unknown`), `AlarmState` (`Active`, `Acked`, `Cleared`).
- **Enrutamiento y macros**: `RouterPort`, `Crosspoint`, `RoutingSalvo`, `SalvoEntry`.
- **Tally / UMD**: `UmdUpdate`, `TallyState`.
- **Sinópticos**: `TopologyLayout`.
- **Seguridad y auditoría**: `UserRole` (`Viewer`, `Operator`, `Admin`), `AuditLogEntry`.

---

## 1.5 Reglas fundamentales del repositorio

Antes de ampliar o personalizar la plataforma conviene conocer las tres reglas que garantizan su mantenibilidad (recogidas en `AGENTS.md`):

1. **Cero OIDs SNMP en C#**: cualquier equipo SNMP se describe únicamente con un archivo JSON declarativo dentro de `profiles/`.
2. **Protocolos fieles a especificación**: los codecs propietarios se implementan a partir de documentación o repositorios oficiales verificados, cubiertos por tests deterministas en `tests/Broadcast.Tests`.
3. **Verificación obligatoria**: cualquier cambio de código .NET debe pasar `dotnet build` y `dotnet test` (actualmente **130/130** pruebas aprobadas) y, si afecta a `web/`, también `npm run build`.

---

[Índice](INDEX.md) | Siguiente: [02 — Instalación y Despliegue](02-instalacion.md)
