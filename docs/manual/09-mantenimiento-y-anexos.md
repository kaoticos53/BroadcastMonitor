# Capítulo 9 — Seguridad, Simuladores, Mantenimiento y Anexos

---

## 9.1 Seguridad, RBAC y Auditoría (`Auth:Enabled`)

Por defecto (`Auth:Enabled: false`), la API opera en modo laboratorio abierto tratando las peticiones como `anonymous` con rol `Admin`. En entornos compartidos o de producción, activa la autenticación en `appsettings.json` o mediante variables de entorno:

```json
{
  "Auth": {
    "Enabled": true,
    "SigningKey": "clave-secreta-larga-de-al-menos-32-caracteres",
    "TokenLifetimeMinutes": 480,
    "Users": [
      { "Username": "admin", "Password": "cambia-esta-password", "Role": "Admin" },
      { "Username": "operador", "Password": "cambia-esta-password", "Role": "Operator" },
      { "Username": "supervisor", "Password": "cambia-esta-password", "Role": "Viewer" }
    ],
    "ApiKeys": [
      { "Name": "automation-bot", "Key": "bm-api-key-secreta", "Role": "Operator" }
    ]
  }
}
```

### Flujo de autenticación, autorización y auditoría

```mermaid
flowchart TD
    REQ["Peticion HTTP o WebSocket SignalR"]
    EN{"Auth:Enabled == true?"}
    DEV["Usuario anonymous (Admin)"]
    CRED["BroadcastAuthHandler (Bearer JWT / ?access_token= / X-Api-Key)"]
    VAL{"Token o API Key valido?"}
    U401["401 Unauthorized"]
    POL{"Politica RBAC (Viewer / Operator / Admin)"}
    U403["403 Forbidden"]
    EXEC["Ejecuta endpoint / MonitoringHub"]
    AUD["Escribe AuditLogEntry en SQLite (AuditLogs)"]

    REQ --> EN
    EN -- "No" --> DEV --> EXEC
    EN -- "Si" --> CRED --> VAL
    VAL -- "No" --> U401
    VAL -- "Si" --> POL
    POL -- "Denegado" --> U403
    POL -- "Permitido" --> EXEC
    EXEC --> AUD
```

- **JWT HS256 sin dependencias NuGet externas**: implementado con BCL en `JwtTokenService`.
- **SignalR**: los clientes WebSocket envían el token en el query string `?access_token=<jwt>`.
- **Automatización M2M**: las integraciones externas pueden usar la cabecera `X-Api-Key`.
- **Auditoría (`AuditLogPanel`)**: la pestaña **`Audit Log`** muestra quién ejecutó cada acción (`ROUTE_TAKE`, `OUTPUT_LOCK`, `OUTPUT_UNLOCK`, `SALVO_UPSERT`, `SALVO_DELETE`, `SALVO_EXECUTE`, `TALLY_SEND`, `COMMAND_EXECUTE`, `ALARM_ACK`, `TOPOLOGY_SAVE`, `CONFIG_UPSERT`, `CONFIG_DELETE`, `DEVICE_UPSERT`, `DEVICE_DELETE`, `AUTH_LOGIN`), con filtros por acción y actor (`GET /api/audit`).

---

## 9.2 Laboratorio de simuladores (`tools/Broadcast.Simulators`)

La solución incluye un proyecto de consola independiente que emula equipos broadcast reales sin hardware físico:

### Formas de arranque

```bash
# Escenario completo Studio A (4 equipos simultáneos: 9990, 8910, 40001, 8010)
dotnet run --project tools/Broadcast.Simulators -- --scenario simulators/studio-a.json

# Perfil JSON individual (p. ej. modo caos Videohub)
dotnet run --project tools/Broadcast.Simulators -- --profile simulators/bmd-videohub-chaos.json

# Preset integrado
dotnet run --project tools/Broadcast.Simulators -- --preset videohub-40x40
```

| Flag CLI | Propósito |
| :--- | :--- |
| `--scenario <ruta>` | Carga un escenario JSON multi-dispositivo (p. ej. `simulators/studio-a.json`). |
| `--profile <ruta>` | Carga un perfil JSON individual (`bmd-videohub-40x40.json`, `bmd-videohub-chaos.json`, `probel-sirius-32x32.json`, `tsl-multiviewer-v5.json`, `nmos-studio-ip.json`). |
| `--preset <nombre>` | `videohub-40x40`, `swp08-32x32`, `tsl-v5-multiviewer`, `nmos-st2110`. |
| `--protocol <tipo>` | `videohub`, `swp08`, `tslumd` o `nmos`. |
| `--port <num>` | Sobrescribe el puerto de escucha. |
| `--inputs <n>` / `--outputs <n>` | Sobrescribe el tamaño de la matriz simulada. |
| `--version <ver>` | Versión del protocolo (p. ej. `3.1` / `5.0` en TSL UMD). |
| `--transport <tcp\|udp>` | Transporte para TSL UMD. |
| `--bind <ip>` | Interfaz de red de escucha (también configurable vía `SIMULATOR_BIND_ADDRESS`, p. ej. `0.0.0.0` en Docker). |

### Teclas interactivas en consola

| Tecla | Acción |
| :---: | :--- |
| `[D]` | Corta / desconecta el servidor (simula caída de red). |
| `[R]` | Restaura la escucha del servidor (prueba reconexión automática). |
| `[F]` | Simula un fallo o inyección de error. |
| `[L]` | Alterna bloqueo (*lock*) de salida. |
| `[T]` | Genera tráfico / cambio de crosspoint o tally simulado. |
| `[A]` | Dispara/alterna una condición de alarma. |
| `[S]` | Muestra el estado actual en consola. |
| `[Q]` | Detiene el simulador y sale. |

---

## Anexo A — Referencia completa de endpoints REST

### Autenticación (`AuthEndpoints`) y Salud

| Método | Ruta | Política RBAC | Descripción |
| :--- | :--- | :---: | :--- |
| `GET` | `/api/health` | Anónimo | Estado de salud (`status: "ok"`, `timestamp`). |
| `POST` | `/api/auth/login` | Anónimo | Valida `Username`/`Password` y devuelve JWT HS256. |
| `GET` | `/api/auth/me` | Anónimo | Devuelve estado de autenticación, usuario y rol actual. |

### Monitorización y control (`MonitoringEndpoints`)

| Método | Ruta | Política RBAC | Descripción |
| :--- | :--- | :---: | :--- |
| `GET` | `/api/devices` | `Viewer` | Lista todos los equipos (SQLite + activos) con estado y capacidades. |
| `GET` | `/api/devices/{deviceId}` | `Viewer` | Resumen de un equipo concreto. |
| `POST` | `/api/devices` | `Admin` | Alta/actualización rápida en tabla `devices`. |
| `DELETE` | `/api/devices/{deviceId}` | `Admin` | Elimina un equipo de `devices` y del registro activo. |
| `GET` | `/api/devices/{deviceId}/parameters` | `Viewer` | Snapshot de parámetros (`?refresh=true` sondea `ITelemetryProvider`). |
| `GET` | `/api/devices/{deviceId}/history` | `Viewer` | Histórico numérico (`?parameterId=...&from=...&to=...`). |
| `GET` | `/api/devices/{deviceId}/ports` | `Viewer` | Entradas y salidas de un equipo `IRouterControl`. |
| `GET` | `/api/devices/{deviceId}/crosspoints` | `Viewer` | Estado actual de crosspoints. |
| `POST` | `/api/devices/{deviceId}/crosspoints/route` | `Operator` | Ejecuta conmutación `Take` (`destinationIndex`, `sourceIndex`, `level`). |
| `POST` | `/api/devices/{deviceId}/take` | `Operator` | Alias de `/crosspoints/route`. |
| `POST` | `/api/devices/{deviceId}/outputs/{destinationIndex}/lock` | `Operator` | Bloquea una salida (`IRouterLockControl`). |
| `POST` | `/api/devices/{deviceId}/outputs/{destinationIndex}/unlock` | `Operator` | Desbloquea una salida (`forceUnlock` opcional). |
| `GET` | `/api/devices/{deviceId}/tallies` | `Viewer` | Lista displays actuales (`ITallyDisplay`). |
| `POST` | `/api/devices/{deviceId}/tallies` | `Operator` | Envía actualización UMD (`screen`, `index`, `text`, `leftTally`, `rightTally`, `textTally`). |
| `POST` | `/api/devices/{deviceId}/commands` | `Operator` | Envía comando genérico al driver (p. ej. `disconnect` en NMOS). |
| `GET` | `/api/alarms` | `Viewer` | Lista alarmas filtrables por `?deviceId=...&state=...`. |
| `GET` | `/api/alarms/history` | `Viewer` | Histórico de transiciones (`?deviceId=...&limit=100`, máx. `1000`). |
| `POST` | `/api/alarms/{alarmId}/acknowledge` | `Operator` | Reconoce una alarma (`ACK`). |
| `POST` | `/api/alarms/{alarmId}/ack` | `Operator` | Alias de `/acknowledge`. |
| `GET` | `/api/topology` | `Viewer` | Obtiene la topología guardada (`nodes`, `edges`). |
| `PUT` | `/api/topology` | `Admin` | Guarda posiciones y enlaces en SQLite. |
| `GET` | `/api/salvos` | `Viewer` | Lista salvos configurados. |
| `POST` | `/api/salvos` | `Admin` | Crea un salvo. |
| `PUT` | `/api/salvos/{salvoId}` | `Admin` | Actualiza un salvo existente. |
| `DELETE` | `/api/salvos/{salvoId}` | `Admin` | Elimina un salvo. |
| `POST` | `/api/salvos/{salvoId}/execute` | `Operator` | Ejecuta todas las rutas de un salvo devolviendo `SalvoExecutionResult`. |
| `GET` | `/api/audit` | `Viewer` | Consulta `AuditLogs` (`?action=...&actor=...&limit=100`, máx. `1000`). |

### Configuración dinámica (`ConfigEndpoints`)

| Método | Ruta | Política RBAC | Descripción |
| :--- | :--- | :---: | :--- |
| `GET` | `/api/config/devices` | `Viewer` | Lista todas las configuraciones persistentes (`DeviceConfigurations`). |
| `POST` | `/api/config/devices` | `Admin` | Crea y aplica en caliente una configuración. |
| `PUT` | `/api/config/devices/{id}` | `Admin` | Actualiza y reinicia en caliente un equipo. |
| `DELETE` | `/api/config/devices/{id}` | `Admin` | Detiene el driver y borra la configuración. |
| `GET` | `/api/config/profiles` | `Viewer` | Lista los perfiles SNMP `.json` válidos en `profiles/`. |
| `GET` | `/api/config/drivers` | `Viewer` | Lista los 7 `DriverType` registrados en `DriverFactory`. |

---

## Anexo B — Eventos SignalR (`/hubs/monitoring`)

Cuando `Auth:Enabled` es `true`, el hub requiere política **`Viewer`**. Los 8 eventos retransmitidos en tiempo real a los clientes suscritos son:

1. `ParameterChanged` — actualización de un parámetro o métrica de telemetría.
2. `AlarmRaised` — nueva alarma `Active`.
3. `AlarmCleared` — alarma resuelta (`Cleared`).
4. `AlarmAcknowledged` — alarma reconocida por un operador (`Acked`).
5. `CrosspointChanged` — cambio de cruce en una matriz.
6. `RouterInventoryChanged` — alta/baja/cambio de etiquetas en inventario dinámico (p. ej. NMOS).
7. `ConnectionStateChanged` — transición de `ConnectionState`.
8. `TallyChanged` — actualización de texto o estado de color UMD/Tally.

---

## Anexo C — CI/CD, SQLite, Backups y Diagnóstico

### Integración continua (`.github/workflows/ci.yml`)

El flujo de GitHub Actions ejecuta dos jobs automáticos:
1. **`build-and-test`**: compila la solución .NET 10 en `Release`, ejecuta **`dotnet test`** (130 pruebas xUnit) y compila `web/` con Node 22 (`npm ci` + `npm run build`).
2. **`docker-build`**: verifica la compilación de los dos `Dockerfile` (aplicación principal y `tools/Broadcast.Simulators/Dockerfile`).

### Tablas de la base de datos SQLite (8 tablas)

| Tabla | Contenido |
| :--- | :--- |
| `DeviceConfigurations` | Configuraciones de drivers gestionadas por `DeviceManagerService`. |
| `devices` | Ficha persistida de equipos conocidos. |
| `alarms` | Estado actual de alarmas. |
| `TelemetrySamples` | Muestras numéricas históricas (sujetas a retención). |
| `AlarmHistory` | Historial de transiciones de alarmas (sujeto a retención). |
| `TopologyLayouts` | Nodos y enlaces del editor `Signal Flow`. |
| `Salvos` | Macros de enrutamiento multi-equipo. |
| `AuditLogs` | Registro de auditoría (sujeto a retención). |

### Backup recomendado

- **Docker**: realiza copia del directorio `./data` (contiene `broadcast.db`), `./profiles` y `./simulators` si usas escenarios propios.
- **Local**: detén la app con `.\run.ps1 -stop` y copia `broadcast_monitor.db` (o la ruta definida en `ConnectionStrings:BroadcastDb`).

### Diagnóstico rápido

| Síntoma | Dónde mirar / qué comprobar |
| :--- | :--- |
| Un equipo no arranca o devuelve `400 Bad Request` | Verifica `DriverType`, que `ProfilePath` exista en `profiles/` (solo nombre `.json`, sin `..`) y que `SettingsJson` sea JSON válido. |
| `409 Conflict` al hacer `Take` | La salida puede estar bloqueada (`IRouterLockControl`), o el equipo no está conectado. Revisa `AlarmConsole` y `AuditLogs`. |
| En Docker no conecta con el simulador | Usa `Host: "broadcast-simulators"` en lugar de `localhost` y confirma que el perfil `--profile simulators` esté levantado. |
| `run.ps1` falla o SignalR no conecta en local | Revisa `logs/api.err.log` y `logs/web.err.log` y confirma respuesta de `http://localhost:5000/api/health`. |
| `401 Unauthorized` o `403 Forbidden` | Si `Auth:Enabled: true`, inicia sesión en `LoginModal` o envía `X-Api-Key` / `Authorization: Bearer` con un rol suficiente (`Viewer` / `Operator` / `Admin`). |

---

Anterior: [08 — Perfiles SNMP Declarativos](08-perfiles-snmp.md) | [Índice](INDEX.md)
