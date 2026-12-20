# SPEC_CORE.md — Especificación del MVP de BroadcastMonitor

## 1. Alcance del MVP

**BroadcastMonitor** es una plataforma modular para monitorizar y controlar equipos broadcast heterogéneos (matrices de vídeo, multiviewers, servidores y hardware genérico vía SNMP, TCP, UDP y puerto Serie) con visualización y operación en tiempo real desde un cliente web.

### Incluido en el MVP
- Modelo de dominio canónico agnóstico al fabricante y al protocolo.
- Arquitectura desacoplada por capacidades (`ITelemetryProvider`, `IAlarmSource`, `IRouterControl`).
- Transportes resilientes (TCP, UDP, Serie, SNMP) con timeouts, `CancellationToken` y reconexión con backoff exponencial.
- Codecs puros sin estado de red y soporte SNMP impulsado 100 % por perfiles JSON declarativos en `/profiles`.
- Bus de eventos en memoria (`System.Threading.Channels`), planificador de sondeo (`PollingScheduler`) y persistencia ligera en SQLite (inventario de equipos, configuración y registro de alarmas/eventos).
- API REST mínima (Minimal APIs) y difusión en tiempo real mediante SignalR (`MonitoringHub`).
- Interfaz web React + TypeScript + Vite conectada por `@microsoft/signalr` para supervisar estado, parámetros, alarmas y ejecutar conmutaciones de matriz (`Crosspoint`).

### Fuera del alcance inicial del MVP
- Autenticación federada/RBAC multi-tenant compleja.
- Históricos de series temporales a gran escala (InfluxDB/TimescaleDB).
- Drivers de protocolos propietarios sin especificación formal aportada.

---

## 2. Entidades Canónicas (`Broadcast.Core`)

Modelos inmutables (`record` / `enum`) sin dependencias externas ni de E/S:

- **`ConnectionState`** (`enum`): estado operativo del enlace con un equipo (`Disconnected`, `Connecting`, `Connected`, `Reconnecting`, `Faulted`).
- **`Device`** (`record`): identidad y metadatos de un equipo gestionado (ID único, nombre, tipo/rol, protocolo/perfil asociado, endpoint de conexión, estado `ConnectionState`, capacidades expuestas).
- **`Parameter`** (`record`): lectura o propiedad observable de un equipo (ID de parámetro, `DeviceId`, nombre, valor tipado/normalizado, unidad opcional, marca temporal UTC y estado de calidad/validez).
- **`Alarm`** (`record`): evento de fallo o advertencia (ID, `DeviceId`, código/origen, severidad —p. ej. `Info`, `Warning`, `Minor`, `Major`, `Critical`—, mensaje, estado activo/reconocido y marcas temporales UTC).
- **`Command`** (`record`): solicitud de acción hacia un equipo (ID, `DeviceId`, nombre/tipo de acción, argumentos clave-valor o payload tipado, marca temporal y resultado/estado de ejecución).
- **`Crosspoint`** (`record`): relación de enrutamiento en una matriz de vídeo/audio (`DeviceId`, `Destination` / salida, `Source` / entrada, nivel opcional —p. ej. Video, Audio, Tally— y estado bloqueado/protegido).

---

## 3. Contratos de Capacidades (`Broadcast.Contracts`)

Interfaces segregadas (ISP) que prohíben una interfaz `IDevice` monolítica:

| Contrato | Responsabilidad |
| :--- | :--- |
| **`ITransport`** | Ciclo de vida de conexión (`ConnectAsync`, `DisconnectAsync`), estado (`ConnectionState`) y envío/recepción de bytes/operaciones de bajo nivel con timeout, `CancellationToken` y reconexión con backoff exponencial. |
| **`IProtocolCodec<TMessage>`** | Codificación y decodificación pura (`Encode` / `Decode` / framing) entre buffers de bytes o texto y mensajes tipados `TMessage`, sin estado de socket ni E/S. |
| **`IDeviceDriver`** | Contrato base de ciclo de vida e identidad de un driver (`DeviceId`, `ConnectionState`, inicialización, arranque/parada y ejecución genérica de `Command` cuando proceda). |
| **`ITelemetryProvider`** | Capacidad opcional para exponer y consultar lecturas `Parameter` del equipo (sondeo o actualización por suscripción). |
| **`IAlarmSource`** | Capacidad opcional para emitir, consultar y sincronizar `Alarm` activas o resueltas. |
| **`IRouterControl`** | Capacidad opcional exclusiva de matrices/enrutadores para consultar y conmutar `Crosspoint` (fuentes, destinos y niveles). |
| **`IEventBus`** | Bus de publicación y suscripción tipado (respaldado por `System.Threading.Channels`) para desacoplar drivers/infraestructura de la capa API/SignalR. |

---

## 4. Flujo de Datos

### Flujo de telemetría, alarmas y estados (lectura / tiempo real)
```text
[Equipo Broadcast]
       │ (bytes / SNMP / tramas)
       ▼
  ITransport (Broadcast.Transports)
       │ (payload crudo)
       ▼
  IProtocolCodec<TMessage> (Broadcast.Protocols)
       │ (mensaje tipado)
       ▼
  IDeviceDriver + Capacidades (Broadcast.Drivers)
       │ (Parameter / Alarm / ConnectionState / Crosspoint)
       ▼
  IEventBus — InMemoryEventBus [Channels] (Broadcast.Infrastructure)
       │ (publicación asíncrona desacoplada)
       ├──► Persistencia SQLite (EF Core)
       ▼
  MonitoringHub — SignalR (Broadcast.Api)
       │ (WebSockets / @microsoft/signalr)
       ▼
  Cliente Web (React + TypeScript + Vite)
```

### Flujo de control (comandos y conmutación)
```text
React UI ──► Minimal API / SignalR (Broadcast.Api)
                ──► Comando / IRouterControl (vía servicio de aplicación / driver)
                ──► IProtocolCodec<TMessage>.Encode
                ──► ITransport.SendAsync
                ──► Equipo Broadcast
```

- **`PollingScheduler`** (`Broadcast.Infrastructure`) dispara periódicamente las lecturas en los drivers que implementan `ITelemetryProvider` o `IAlarmSource` (p. ej. equipos SNMP) y publica los cambios resultantes en `IEventBus`.
- **Perfiles SNMP (`/profiles`)**: los drivers SNMP cargan archivos JSON declarativos con los OIDs, tipos de dato, escalas y reglas de alarma; ningún OID se hardcodea en C#.

---

## 5. Fases del MVP y Criterios de Aceptación

### Fase 0 — Gobernanza y Especificación (actual)
- **Entregables**: `AGENTS.md` y `SPEC_CORE.md` en la raíz del repositorio.
- **Criterios de aceptación**:
  - Reglas de arquitectura de los 7 proyectos, prohibiciones y flujos documentados y aprobados por el usuario.
  - Ningún código C# ni React creado prematuramente.

### Fase 1 — Estructura de Solución, Dominio y Contratos
- **Entregables**: archivo de solución, los 7 proyectos bajo `src/` con referencias estrictas según `AGENTS.md`, `tests/Broadcast.Tests`, entidades en `Broadcast.Core` e interfaces en `Broadcast.Contracts`.
- **Criterios de aceptación**:
  - `Broadcast.Core` compila con cero referencias a paquetes externos o proyectos.
  - `Broadcast.Contracts` solo referencia `Broadcast.Core` y no define ninguna interfaz `IDevice` monolítica.
  - Tests unitarios en `tests/Broadcast.Tests` validan invariantes/inmutabilidad de las entidades canónicas.
  - `dotnet build` y `dotnet test` pasan con 0 errores.

### Fase 2 — Transportes y Codecs Puros
- **Entregables**: `TcpTransport`, `UdpTransport`, `SerialTransport`, `SnmpTransport` en `Broadcast.Transports`; cargador/modelo de perfiles JSON en `/profiles` y codecs puros en `Broadcast.Protocols` (solo de protocolos abiertos o cuya especificación se haya aportado).
- **Criterios de aceptación**:
  - Todos los transportes soportan timeout, `CancellationToken` y política de reconexión con backoff exponencial verificada por tests.
  - Todos los codecs en `Broadcast.Protocols` se testean al 100 % con `byte[]`/texto en memoria sin abrir sockets.
  - Cero OIDs SNMP hardcodeados en archivos `.cs`.
  - `dotnet build` y `dotnet test` pasan con 0 errores.

### Fase 3 — Drivers e Infraestructura
- **Entregables**: drivers canónicos en `Broadcast.Drivers` (incluyendo driver SNMP dirigido por perfiles `/profiles` y driver/simulador de matriz con `IRouterControl` si aplica); `InMemoryEventBus` (Channels), `PollingScheduler` y DbContext EF Core + SQLite en `Broadcast.Infrastructure`.
- **Criterios de aceptación**:
  - Los drivers solo implementan las interfaces de capacidad que les corresponden y son testeados con fakes de `ITransport`.
  - `InMemoryEventBus` entrega eventos a múltiples suscriptores concurrentes respetando cancelación y backpressure.
  - `PollingScheduler` sondea intervalos configurables sin bloquear hilos y propaga cambios al `IEventBus`.
  - Persistencia en SQLite validada con tests automatizados (migración/creación de esquema y CRUD básico).
  - `dotnet build` y `dotnet test` pasan con 0 errores.

### Fase 4 — API y Tiempo Real (`Broadcast.Api`)
- **Entregables**: Minimal APIs (consulta de equipos, parámetros, alarmas, envío de comandos y conmutación de crosspoints) y `MonitoringHub` (SignalR) suscrito a `IEventBus`.
- **Criterios de aceptación**:
  - `Broadcast.Api` no contiene referencias directas a sockets ni llamadas directas a `ITransport`.
  - Eventos publicados en `IEventBus` se retransmiten en tiempo real por `MonitoringHub`.
  - Tests de integración (`WebApplicationFactory` / `TestServer`) validan endpoints HTTP y difusión por SignalR.
  - `dotnet build` y `dotnet test` pasan con 0 errores.

### Fase 5 — Frontend React + TypeScript + Vite
- **Entregables**: aplicación cliente SPA conectada a `Broadcast.Api` y `MonitoringHub` vía `@microsoft/signalr`.
- **Criterios de aceptación**:
  - Visualización en tiempo real de lista de equipos con su `ConnectionState`, panel de `Parameter`, consola de `Alarm` y panel de conmutación de `Crosspoint` para equipos con `IRouterControl`.
  - Reconexión automática del cliente SignalR reflejada en la UI.
  - `npm run build` compila sin errores de TypeScript/Vite y `dotnet build` + `dotnet test` siguen pasando con 0 errores.
