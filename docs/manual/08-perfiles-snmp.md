# Capítulo 8 — Perfiles SNMP Declarativos

Por regla estricta de arquitectura (`AGENTS.md`), **BroadcastMonitor prohíbe escribir OIDs SNMP literales en código C#**. Todo equipo SNMP (tablas, métricas, unidades, enumeraciones y reglas de alarma) se describe mediante archivos JSON declarativos dentro de la carpeta **`profiles/`**.

---

## 8.1 Pipeline de monitorización SNMP

```mermaid
flowchart LR
    JSON["profiles/*.json (Definicion declarativa)"]
    PAR["SnmpProfileParser (Validacion de esquema)"]
    SCH["PollingScheduler (PeriodicTimer)"]
    TR["SnmpTransport (SharpSnmpLib v1/v2c GET/WALK)"]
    MAP["SnmpProfileMapper (Escala, offset, enumMap, alarmRule)"]
    BUS["IEventBus (ParameterChanged / AlarmRaised / AlarmCleared)"]

    JSON --> PAR
    PAR --> SCH
    SCH --> TR
    TR --> MAP
    MAP --> BUS
```

---

## 8.2 Esquema JSON actual (`metrics`)

El esquema estándar validado por `SnmpProfileParser` utiliza:

- Cabecera: `profileId`, `name`, `vendor`, `deviceType`, `version` (`v1` o `v2c`), `defaultPort` (`161`), `pollIntervalSeconds`.
- Lista **`metrics`**, donde cada elemento admite:
  - `id`, `name`, `oid`: identificador único, nombre legible y OID numérico.
  - `mode`: **`get`** (valor escalar) o **`walk`** (subárbol/tabla SNMP).
  - `dataType`: **`string`**, **`integer`**, **`double`**, **`boolean`**, **`timeTicks`** o **`enum`**.
  - `scale` y `offset` (opcionales): transformación lineal `valor * scale + offset`.
  - `unit` (opcional): unidad mostrada en UI y gráficas (`°C`, `%`, `s`, `RPM`, `MB`, etc.).
  - `enumMap` (opcional): diccionario que traduce códigos enteros a etiquetas legibles (p. ej. `"1": "OK", "2": "Warning", "3": "Fault"`).
  - `alarmRule` (opcional): evaluación automática con `condition`, `threshold`, `severity`, `code` y `message`.

### Condiciones `alarmRule` soportadas

| Valor de `condition` | Evaluación |
| :--- | :--- |
| `equals` | Igual al umbral (`threshold`). |
| `notEquals` | Distinto al umbral. |
| `greaterThan` | Estrictamente mayor que el umbral. |
| `lessThan` | Estrictamente menor que el umbral. |
| `greaterThanOrEqual` | Mayor o igual al umbral. |
| `lessThanOrEqual` | Menor o igual al umbral. |

> **Compatibilidad legada**: `SnmpProfileParser` sigue aceptando el formato anterior basado en arrays separados `parameters` (con `valueMap`) y `alarms`, como el que utiliza `profiles/generic-mib2.json`. Para perfiles nuevos se recomienda siempre el formato `metrics`.

---

## 8.3 Catálogo de los 5 perfiles incluidos en `profiles/`

| Archivo | Estándar / Origen | `pollIntervalSeconds` | Métricas principales | Alarmas automáticas |
| :--- | :--- | :---: | :--- | :--- |
| **`generic-mib2.json`** | IETF RFC 1213 (MIB-II, formato legado `parameters`/`alarms`) | `5 s` (`5000 ms`) | `sysDescr`, `sysUpTime`, `sysName`, `ifNumber`, `ifOperStatus1` | `NO_INTERFACES` (`ifNumber == 0`) |
| **`windows-lhm.json`** | Ejemplo LibreHardwareMonitor (PEN RFC 5612 `32473`) | `5 s` | `cpu_temp` (`0.1 °C`), `cpu_load` (`%`), `psu_health` (`enum`), `fan_rpm` (`walk`, `RPM`) | `CPU_TEMP_HIGH` (`> 75`), `CPU_LOAD_CRITICAL` (`>= 95`), `PSU_FAULT` (`== 3`), `FAN_RPM_LOW` (`< 500`) |
| **`ups-rfc1628.json`** | IETF RFC 1628 (`UPS-MIB`) | `10 s` | `ups_battery_status` (`enum`), `ups_charge_remaining` (`%`), `ups_battery_temp` (`°C`), `ups_output_source` (`enum`), `ups_alarms_present` | `UPS_BATTERY_LOW` (`>= 3`), `UPS_CHARGE_LOW` (`< 30`), `UPS_TEMP_HIGH` (`> 45`), `UPS_ON_BATTERY` (`== 5`), `UPS_ACTIVE_ALARM` (`> 0`) |
| **`switch-ifmib.json`** | IETF RFC 2863 (`IF-MIB`) | `10 s` | `sys_name`, `sys_uptime` (`0.01 s`), `if_number`, `if_oper_status` (`walk`), `if_in_errors` (`walk`), `if_out_errors` (`walk`) | `PORT_LINK_DOWN` (`== 2`), `PORT_IN_ERRORS` (`> 0`), `PORT_OUT_ERRORS` (`> 0`) |
| **`host-resources-rfc2790.json`** | IETF RFC 2790 (`HOST-RESOURCES-MIB`) | `10 s` | `hr_system_uptime` (`0.01 s`), `hr_system_processes`, `hr_memory_size_mb` (`MB`), `hr_processor_load` (`walk`, `%`) | `CPU_CORE_HIGH` (`>= 90`) |

---

## 8.4 Ejemplo real (`profiles/ups-rfc1628.json`, fragmento)

```json
{
  "profileId": "ups-rfc1628",
  "name": "Standard UPS (RFC 1628 UPS-MIB)",
  "vendor": "IETF Standard",
  "deviceType": "Ups",
  "version": "v2c",
  "defaultPort": 161,
  "pollIntervalSeconds": 10,
  "metrics": [
    {
      "id": "ups_battery_status",
      "name": "Battery Status",
      "oid": "1.3.6.1.2.1.33.1.2.1.0",
      "mode": "get",
      "dataType": "enum",
      "enumMap": {
        "1": "unknown",
        "2": "batteryNormal",
        "3": "batteryLow",
        "4": "batteryDepleted"
      },
      "alarmRule": {
        "condition": "greaterThanOrEqual",
        "threshold": "3",
        "severity": "critical",
        "code": "UPS_BATTERY_LOW",
        "message": "UPS battery status is low or depleted."
      }
    }
  ]
}
```

---

## 8.5 Cómo crear y cargar un perfil nuevo

1. Crea un archivo `.json` en `profiles/` (por ejemplo `profiles/mi-equipo.json`) siguiendo el esquema `metrics` mostrado arriba.
2. Verifica que la API lo detecta sin reiniciar (en Docker, `./profiles:/app/profiles:ro` ya está montado como volumen):
   ```bash
   curl http://localhost:5000/api/config/profiles
   ```
3. Selecciona **`SnmpGeneric`** en **`Manage`** (`DeviceConfigModal`), elige el nuevo perfil en el desplegable **`ProfilePath`** e indica `{"community":"public"}` (o la comunidad de solo lectura de tu equipo) en `SettingsJson`.
4. Si deseas validar automáticamente el perfil dentro de la suite de pruebas, ejecuta:
   ```bash
   dotnet test --filter SnmpProfileTests
   ```
   El test `AllBuiltInProfiles_ParseRoundTripAndEvaluateStandardRfcAlarms` verifica todos los perfiles JSON incluidos en `profiles/`.

> **Seguridad de rutas**: `SnmpProfileLoader` valida que `ProfilePath` sea un nombre relativo `.json` dentro del directorio `profiles/` configurado, bloqueando intentos de *path traversal* (`..`).

---

Anterior: [07 — Alarmas, Telemetría e Históricos](07-alarmas-historicos.md) | [Índice](INDEX.md) | Siguiente: [09 — Seguridad, Simuladores, Mantenimiento y Anexos](09-mantenimiento-y-anexos.md)
