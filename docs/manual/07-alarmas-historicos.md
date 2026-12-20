# Capítulo 7 — Alarmas, Telemetría e Históricos

**BroadcastMonitor** combina supervisión inmediata en memoria (publicada al instante vía SignalR) con persistencia histórica en lote sobre SQLite para gráficas de tendencia y trazabilidad de alarmas.

---

## 7.1 Ciclo de vida de una alarma

Toda alarma utiliza las severidades canónicas **`Ok`**, **`Warning`**, **`Critical`** y **`Unknown`**, y transita por los estados **`Active`**, **`Acked`** y **`Cleared`**:

```mermaid
stateDiagram-v2
    [*] --> Active: AlarmRaisedEvent (fallo / umbral)
    Active --> Acked: POST /api/alarms/{id}/ack (Operador)
    Active --> Cleared: AlarmClearedEvent (recuperacion automatica)
    Acked --> Cleared: AlarmClearedEvent (condicion resuelta)
    Cleared --> [*]
```

- Cuando el operador pulsa **`ACK`**, `MonitoringEndpoints` delega primero en el `IAlarmSource` del driver propietario (si está activo) o actualiza directamente la tabla `alarms`, publica `AlarmAcknowledgedEvent` en `IEventBus`, emite `AlarmAcknowledged` por SignalR y deja registro `ALARM_ACK` en `AuditLogs`.
- Cuando la condición desaparece (p. ej. el socket se reconecta o la métrica SNMP vuelve a rango), el driver emite `AlarmClearedEvent` y la alarma pasa a **`Cleared`**.

---

## 7.2 Consola de alarmas (`AlarmConsole`)

El panel **`Alarm Console (N)`** de la vista `Operations` ofrece:
- **Filtros por estado**: `All`, `Active`, `Acked` y `Cleared`.
- **Filtro por equipo**: casilla **`Selected device only`** para aislar el dispositivo seleccionado.
- **Botón `ACK`**: disponible en alarmas en estado `Active` (requiere rol `Operator` cuando `Auth:Enabled` es `true`).

### Alarmas automáticas generadas por los drivers

| Código | Origen | Severidad | Cuándo se activa |
| :--- | :--- | :--- | :--- |
| **`CONNECTION_LOST`** | `Videohub`, `Swp08`, `TslUmd`, `Nmos` | `Critical` | Pérdida de conexión o error sostenido al contactar con el equipo o Registry IS-04. Se limpia automáticamente al recuperar la conexión. |
| **`NMOS_ROUTE_FAILED`** | `Nmos` | `Warning` / `Critical` | Error al descargar el SDP o aplicar `PATCH /staged` en IS-05. |
| **`TEMP_HIGH`** | `SimulatedTelemetry` | `Warning` | Cuando `cpu_temp` alcanza o supera `75 °C`. |
| **Reglas `alarmRule`** | `SnmpGeneric` | Según perfil JSON | Cuando una métrica SNMP cumple la condición configurada en `profiles/*.json` (véase [Capítulo 8](08-perfiles-snmp.md)). |

---

## 7.3 Gráficas de telemetría e histórico (`DeviceDetailPanel`)

El panel **`Device Detail & History`** contiene dos pestañas:

1. **`Telemetry Charts`**:
   - Representa gráficas de línea interactivas con **`recharts`** para los parámetros numéricos del equipo seleccionado.
   - Selectores de rango temporal: **`15m`**, **`1h`** y **`24h`** (`GET /api/devices/{id}/history?parameterId=...&from=...&to=...`).
   - Muestra el valor actual, mínimo y máximo del periodo y añade en tiempo real las nuevas muestras numéricas que llegan por SignalR (`ParameterChanged`).

2. **`Alarm History`**:
   - Muestra las últimas **100** transiciones históricas del equipo consultando `GET /api/alarms/history?deviceId=...&limit=100` (el endpoint acepta un máximo de `1000`).

---

## 7.4 Grabación en lote y política de retención

Para evitar que ráfagas de telemetría bloqueen el flujo en tiempo real, `Broadcast.Infrastructure` separa el camino caliente (`IEventBus` → SignalR) del almacenamiento en SQLite:

- **`TelemetryRecorderService`**: se suscribe al `IEventBus` mediante un canal acotado con política `DropOldest` y persiste lotes en las tablas `TelemetrySamples` y `AlarmHistory`.
- **`RetentionCleanupService`**: se ejecuta periódicamente y purga registros antiguos de **`TelemetrySamples`**, **`AlarmHistory`** y **`AuditLogs`**.

Valores por defecto configurables en `src/Broadcast.Api/appsettings.json`:

| Clave | Valor por defecto | Función |
| :--- | :---: | :--- |
| `TelemetryRecorder:MaxBatchSize` | `50` | Máximo de registros por escritura en lote. |
| `TelemetryRecorder:FlushInterval` | `"00:00:01"` | Tiempo máximo antes de volcar el lote pendiente. |
| `TelemetryRecorder:BufferCapacity` | `4096` | Capacidad de cola interna antes de descartar los elementos más antiguos. |
| `Retention:Days` | `30` | Antigüedad máxima conservada antes de purgar. |
| `Retention:CleanupInterval` | `"01:00:00"` | Frecuencia de ejecución del servicio de limpieza. |

---

Anterior: [06 — Sinópticos y Flujo de Señal](06-sinopticos.md) | [Índice](INDEX.md) | Siguiente: [08 — Perfiles SNMP Declarativos](08-perfiles-snmp.md)
