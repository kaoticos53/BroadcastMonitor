# Capítulo 5 — Matriz XY, Lock/Unlock, Salvos y Tally/UMD

Este capítulo describe los controles operativos en tiempo real para matrices (`RouterControl`), bloqueos de salida (`RouterLockControl`), macros multi-crosspoint (`SalvoPanel`) y pantallas de señalización Tally/UMD (`TallyDisplay`).

---

## 5.1 Panel de matriz (`RouterMatrixPanel`)

Cuando seleccionas un equipo con capacidad `RouterControl` (`Videohub`, `Swp08`, `Nmos` o `SimulatedRouter`), el panel **`Router Matrix Control`** se activa automáticamente con dos modos de trabajo:

- **`XY Matrix`**: cuadrícula interactiva de entradas frente a salidas usando las etiquetas reales del equipo (`INPUT LABELS`/`OUTPUT LABELS` en Videohub, `label` de *senders*/*receivers* en NMOS o numeración configurada en SW-P-08). La intersección activa se muestra resaltada y un clic ejecuta el **Take** inmediato.
- **`Table`**: listado tabular compacto de salidas con su origen actual, útil para pantallas pequeñas o matrices grandes.

Controles disponibles:
- Filtros rápidos **`Filter inputs…`** y **`Filter outputs…`** con botón **`Clear`**.
- Selector de nivel (`Video`, `Monitoring`, `Serial`, `Audio`, `Data`, `Mux` según los niveles expuestos por el equipo).
- Botones **`Lock`** y **`Unlock`** por salida cuando el driver implementa **`RouterLockControl`** (`Videohub` y `SimulatedRouter`).

---

## 5.2 Flujo de una conmutación `Take`

### Flujo genérico (Videohub / SW-P-08 / SimulatedRouter)

```mermaid
sequenceDiagram
    actor Op as "Operador"
    participant UI as "RouterMatrixPanel (React)"
    participant API as "MonitoringEndpoints (/take)"
    participant DRV as "IRouterControl (Driver)"
    participant COD as "Codec + ITransport"
    participant HW as "Matriz Broadcast"
    participant BUS as "IEventBus + SignalR"

    Op->>UI: Clic en cruce (salida D, entrada S)
    UI->>API: POST /api/devices/{id}/take
    API->>DRV: RouteAsync(D, S, level)
    DRV->>COD: Codifica comando (ASCII / SW-P-08)
    COD->>HW: Envia trama por TCP
    HW-->>COD: ACK / Tally actualizado
    COD-->>DRV: Mensaje decodificado
    DRV->>BUS: CrosspointChangedEvent
    BUS-->>UI: SignalR CrosspointChanged
    API-->>UI: 200 OK (Crosspoint)
```

Detalles específicos por protocolo:
- **Blackmagic Videohub**: aplica control de flujo FIFO con `MAX_IN_FLIGHT = 4` y `ACK_TIMEOUT = 2 s`. Si la salida está bloqueada por el propio equipo u otro controlador, la API devuelve `409 Conflict` y el registro queda en `AuditLogs` con `succeeded = false`.
- **Pro-Bel SW-P-08**: encapsula cada comando entre `DLE STX` (`0x10 0x02`) y `DLE ETX` (`0x10 0x03`), escapando bytes `0x10` como `0x10 0x10` (*byte stuffing*) y añadiendo `BYTE_COUNT` y `CHECKSUM` en complemento a dos módulo 256.

### Flujo específico AMWA NMOS (IS-04 v1.3 + IS-05 v1.1)

En NMOS las entradas representan **Senders** y las salidas representan **Receivers**. Al ejecutar `TakeAsync`, `NmosRouterDriver` realiza la negociación HTTP/SDP contra el nodo propietario del *receiver*:

```mermaid
sequenceDiagram
    actor Op as "Operador"
    participant API as "MonitoringEndpoints (/take)"
    participant DRV as "NmosRouterDriver"
    participant REG as "Query API IS-04 (v1.3)"
    participant RX as "Connection API IS-05 (v1.1)"
    participant BUS as "IEventBus + SignalR"

    Op->>API: POST /api/devices/{id}/take
    API->>DRV: RouteAsync(destIdx, srcIdx, level)
    DRV->>REG: Consulta sender y receiver en cache
    DRV->>RX: GET manifest_href del sender (fallback /transportfile)
    RX-->>DRV: Archivo SDP (SMPTE ST 2110)
    DRV->>RX: PATCH /single/receivers/{id}/staged (activate_immediate)
    RX-->>DRV: 200 OK (estado staged/active)
    DRV->>BUS: CrosspointChangedEvent
    BUS-->>API: Actualizacion en tiempo real
    API-->>Op: 200 OK (Crosspoint)
```

Si la petición HTTP o la activación falla, el driver publica la alarma **`NMOS_ROUTE_FAILED`**. Adicionalmente, con `enableWebSocket: true`, el driver se suscribe a *grains* WebSocket de IS-04 v1.3 (`/devices`, `/senders`, `/receivers`) y emite `RouterInventoryChanged` cuando aparecen o desaparecen flujos; si WebSocket no está disponible, conmuta automáticamente al sondeo periódico (`pollIntervalSeconds`).

Para desconectar un *receiver* NMOS existe el comando **`disconnect`** vía `POST /api/devices/{id}/commands` con `action: "disconnect"`.

---

## 5.3 Bloqueo y desbloqueo de salidas (`IRouterLockControl`)

Los equipos que implementan `IRouterLockControl` (`Videohub` y `SimulatedRouter`) exponen los botones **`Lock`** y **`Unlock`** directamente en `RouterMatrixPanel` y dos endpoints REST (política `Operator`):

```http
POST /api/devices/{deviceId}/outputs/{destinationIndex}/lock
Content-Type: application/json

{ "level": "Video" }
```

```http
POST /api/devices/{deviceId}/outputs/{destinationIndex}/unlock
Content-Type: application/json

{ "level": "Video", "forceUnlock": false }
```

En `SimulatedRouter`, la salida **AUX 6** (índice `7`) arranca bloqueada por defecto para permitir probar la protección contra conmutaciones accidentales (`409 Conflict`).

---

## 5.4 Salvos y macros multi-equipo (`SalvoPanel`)

Un **Salvo** (`RoutingSalvo`) agrupa una o varias entradas `(DeviceId, DestinationIndex, SourceIndex, Level)` que se ejecutan en secuencia sobre una o múltiples matrices (incluso combinando Videohub, SW-P-08 y NMOS en la misma macro). Los salvos se persisten en la tabla SQLite `Salvos`.

Flujo de trabajo en **`Routing Salvos (Macros)`**:
1. Crea o edita un salvo (`+ Add Route` para añadir cruces manualmente o **`Add current selected routes`** para capturar rutas actuales).
2. Guarda con **`Save Salvo`** (requiere rol `Admin`).
3. Ejecuta con **`Execute`** (requiere rol `Operator`).

La respuesta `SalvoExecutionResult` de `POST /api/salvos/{salvoId}/execute` informa con precisión si todas las rutas tuvieron éxito (`AllSucceeded`), cuántas pasaron (`SucceededCount`), cuántas fallaron (`FailedCount`) y el detalle individual por entrada (reporte de fallo parcial).

---

## 5.5 Control de Tally / UMD (`TallyDisplayPanel`)

Al seleccionar un dispositivo con capacidad **`TallyDisplay`** (`TslUmd`), se habilita el panel **`Tally / UMD Displays`**:

- **`Load`**: consulta el estado actual de displays (`GET /api/devices/{deviceId}/tallies`).
- **`Screen`** e **`Index`**: identifican el monitor/pantalla y la dirección UMD destino.
- **`UMD Text`**: texto del rótulo (en TSL **v3.1** se trunca/rellena de forma segura a **16 caracteres ASCII**; en **v5.0** admite longitud variable).
- **`Left Tally`**, **`Right Tally`** y **`Text Tally`**: seleccionables entre `Off`, `Red`, `Green` y `Amber`.
- **`Send UMD`**: envía la trama (`POST /api/devices/{deviceId}/tallies`, política `Operator`) y sincroniza el estado en tiempo real con el resto de clientes conectados mediante el evento SignalR **`TallyChanged`**.

Ejemplo de petición directa a la API:

```http
POST /api/devices/tsl-mv-v5/tallies
Content-Type: application/json

{
  "screen": 0,
  "index": 1,
  "text": "CAM 1 PGM",
  "leftTally": "Red",
  "rightTally": "Off",
  "textTally": "Green"
}
```

---

Anterior: [04 — Configuración de Equipos y Drivers](04-configuracion-equipos.md) | [Índice](INDEX.md) | Siguiente: [06 — Sinópticos y Flujo de Señal](06-sinopticos.md)
