# Capítulo 4 — Configuración de Equipos y Drivers

**BroadcastMonitor** almacena las configuraciones de equipos en SQLite (tabla `DeviceConfigurations`) y gestiona su ciclo de vida **en caliente (*hot-reload*)** mediante `DeviceManagerService`, sin necesidad de reiniciar `Broadcast.Api`.

---

## 4.1 Alta persistente (`Manage`) frente a alta rápida (`+ Quick`)

| Característica | `Manage` (`DeviceConfigModal`) | `+ Quick` |
| :--- | :--- | :--- |
| Endpoints | `GET/POST/PUT/DELETE /api/config/devices` | `POST /api/devices` |
| Tabla SQLite | `DeviceConfigurations` | `devices` |
| Instancia driver real | Sí, mediante `DriverFactory` y `DeviceManagerService` | No (solo registra metadatos del equipo) |
| Autoarranque al reiniciar | Sí, si `Enabled: true` | No levanta conexión de transporte |
| *Hot-reload* al editar/borrar | Sí, detiene la instancia anterior y arranca la nueva | No aplica |

Para operar cualquier equipo real, agente SNMP o simulador externo, utiliza siempre **`Manage`**.

---

## 4.2 Ciclo de vida *hot-reload*

Al iniciar `Broadcast.Api`, `DeviceManagerService` lee de SQLite todas las filas de `DeviceConfigurations` con `Enabled = true`, solicita a `DriverFactory` la instancia del driver correspondiente, la registra en `InMemoryDeviceRegistry` (exponiendo sus capacidades reales) y llama a `StartAsync`. Al crear, actualizar o borrar una configuración desde la UI o la API REST ocurre la siguiente secuencia:

```mermaid
sequenceDiagram
    actor Admin
    participant UI as "DeviceConfigModal (React)"
    participant API as "ConfigEndpoints (/api/config/devices)"
    participant DM as "DeviceManagerService"
    participant DB as "SQLite (DeviceConfigurations)"
    participant DF as "DriverFactory"
    participant REG as "InMemoryDeviceRegistry"
    participant DRV as "IDeviceDriver"

    Admin->>UI: Guarda equipo (POST o PUT)
    UI->>API: JSON DeviceConfigurationRequest
    API->>DM: UpsertAndApplyAsync(config)
    DM->>DF: Valida y crea instancia segun DriverType
    DM->>DB: Persiste configuracion
    opt Instancia previa activa
        DM->>DRV: StopAsync() y DisposeAsync()
        DM->>REG: Unregister(id)
    end
    opt Enabled = true
        DM->>REG: Register(nuevoDriver)
        DM->>DRV: StartAsync()
    end
    DM-->>API: DeviceConfiguration guardada
    API-->>UI: 201 Created / 200 OK
```

---

## 4.3 Catálogo de los 7 `DriverType` soportados

La lista dinámica expuesta por `GET /api/config/drivers` procede de `DriverFactory`:

| `DriverType` | Puerto por defecto | Transporte | Capacidades ISP | Notas clave |
| :--- | :---: | :--- | :--- | :--- |
| **`Videohub`** | `9990` | TCP | `RouterControl`, `RouterLockControl` | Autodetección de tamaño, etiquetas, bloqueos y estados al conectar. Ventana FIFO (`MAX_IN_FLIGHT=4`, `ACK_TIMEOUT=2s`). |
| **`Swp08`** | `8910` | TCP | `RouterControl` | Pro-Bel SW-P-08 binario (`DLE STX`/`DLE ETX`, *byte stuffing* `0x10`, checksum C2 mod 256). |
| **`Nmos`** | `80` (sim `8010`) | HTTP/REST + WS | `RouterControl` | AMWA NMOS IS-04 v1.3 (Query + WebSocket) e IS-05 v1.1 (Connection Management). |
| **`TslUmd`** | `40001` | UDP o TCP | `TallyDisplay` | TSL UMD v3.1 (18 bytes fijos) y v5.0 (PBC/VER/FLAGS/SCREEN/INDEX/CONTROL/LENGTH). |
| **`SnmpGeneric`** | `161` | UDP | `TelemetryProvider`, `AlarmSource` | Requiere `ProfilePath` relativo (`.json` dentro de `profiles/`, validado contra *path traversal*). |
| **`SimulatedRouter`** | N/A | Memoria | `RouterControl`, `RouterLockControl` | Matriz virtual 8×8 de nivel `Video` (`AUX 6`, índice `7`, arranca bloqueada). |
| **`SimulatedTelemetry`** | N/A | Memoria | `TelemetryProvider`, `AlarmSource` | Parámetro `cpu_temp` oscilando entre `58–82 °C`; alarma `TEMP_HIGH` si ≥ `75 °C`. |

---

## 4.4 Campos de configuración y `SettingsJson`

Cada registro de `DeviceConfigurations` incluye:
- `Id`: identificador único (p. ej. `vh-studio-a`).
- `Name`: nombre legible mostrado en UI y sinóptico.
- `DriverType`: uno de los 7 valores exactos de la tabla anterior.
- `Host`: IP o nombre DNS (en Docker Compose, `broadcast-simulators` para el laboratorio incluido).
- `Port`: puerto TCP/UDP/HTTP.
- `Enabled`: `true` para arrancar el driver automáticamente; `false` para conservar la ficha parada.
- `ProfilePath`: obligatorio solo en `SnmpGeneric` (nombre de archivo dentro de `profiles/`, p. ej. `ups-rfc1628.json`).
- `SettingsJson`: cadena JSON opcional con parámetros específicos del driver.

### Claves `SettingsJson` exactas por driver

#### `Swp08`
| Clave | Rango | Por defecto | Descripción |
| :--- | :---: | :---: | :--- |
| `matrix` | `0..15` | `0` | Número de matriz SW-P-08. |
| `level` | `0..15` | `0` | Nivel lógico SW-P-08. |
| `inputCount` | `1..1024` | `16` | Cantidad de entradas expuestas en la matriz XY. |
| `outputCount` | `1..1024` | `16` | Cantidad de salidas expuestas en la matriz XY. |

Ejemplo para el simulador `probel-sirius-32x32.json`:
```json
{
  "matrix": 0,
  "level": 0,
  "inputCount": 32,
  "outputCount": 32
}
```

#### `Nmos`
| Clave | Rango / Valores | Por defecto | Descripción |
| :--- | :--- | :---: | :--- |
| `scheme` | `"http"` / `"https"` | `"http"` | Esquema HTTP del Registry IS-04. |
| `apiVersion` / `queryApiVersion` | texto | `"v1.3"` | Versión de Query API (`/x-nmos/query/<ver>/`). |
| `connectionApiVersion` | texto | `"v1.1"` | Versión de Connection API (`/x-nmos/connection/<ver>/`). |
| `pollIntervalSeconds` | `1..3600` | `5` | Intervalo de sondeo periódico (o *fallback* si cae WS). |
| `timeoutSeconds` | `1..120` | `5` | Timeout por petición HTTP. |
| `authorization` | texto | vacío | Cabecera `Authorization` opcional. |
| `enableWebSocket` | booleano | `true` | Activa suscripciones IS-04 v1.3 por WebSocket (`/devices`, `/senders`, `/receivers`). |

Ejemplo para el simulador `nmos-studio-ip.json`:
```json
{
  "scheme": "http",
  "queryApiVersion": "v1.3",
  "connectionApiVersion": "v1.1",
  "pollIntervalSeconds": 5,
  "timeoutSeconds": 5,
  "enableWebSocket": true
}
```

#### `TslUmd`
| Clave | Rango / Valores | Por defecto | Descripción |
| :--- | :--- | :---: | :--- |
| `version` | `"3.1"` / `"5.0"` | `"5.0"` | Versión del protocolo TSL UMD. |
| `transport` | `"udp"` / `"tcp"` | `"udp"` | Transporte de red. |
| `dleStx` | booleano | `true` en v5.0 TCP | Activa framing `DLE STX` sobre TCP. |
| `brightness` | `0..3` | `3` | Brillo de los indicadores tally. |
| `localPort` | `0..65535` | `0` | Puerto local de escucha opcional (UDP). |

Ejemplo:
```json
{
  "version": "5.0",
  "transport": "tcp",
  "dleStx": true,
  "brightness": 3
}
```

#### `SnmpGeneric`
| Clave | Por defecto | Descripción |
| :--- | :---: | :--- |
| `community` | `"public"` | Comunidad SNMP v1/v2c. |

Ejemplo (combinado con `ProfilePath: "ups-rfc1628.json"` y `Port: 161`):
```json
{
  "community": "public"
}
```

> **Equipos simulados en Docker**: si levantas `docker compose --profile simulators up -d --build`, los cuatro dispositivos de `simulators/studio-a.json` quedan accesibles con `Host: "broadcast-simulators"` en los puertos `9990` (`Videohub`), `8910` (`Swp08`), `40001` (`TslUmd`) y `8010` (`Nmos`).

---

Anterior: [03 — Interfaz Web de Operación](03-interfaz-web.md) | [Índice](INDEX.md) | Siguiente: [05 — Matriz XY, Lock/Unlock, Salvos y Tally/UMD](05-matriz-xy.md)
