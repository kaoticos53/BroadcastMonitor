# Drivers Backlog

Registro de protocolos y drivers implementados en **BroadcastMonitor**.

| ID | Protocolo / Estándar | Transporte | Capacidades (ISP) | Estado | Notas |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `videohub` | Blackmagic Design Videohub | TCP (`9990`) | `IRouterControl` | `done` | Autodescubrimiento de tamaño, etiquetas, locks y estados; ventana FIFO de 4 ACKs y reconexión. |
| `swp08` | Pro-Bel SW-P-08 | TCP (`8910`) | `IRouterControl` | `done` | Codec binario puro (`DLE STX`/`DLE ETX`, byte stuffing `0x10`, checksum C2 mod 256). |
| `snmp-generic` | SNMP v1 / v2c (perfiles JSON) | UDP (`161`) | `ITelemetryProvider`, `IAlarmSource` | `done` | Sin OIDs literales en C#; perfiles declarativos en `/profiles` (`get`/`walk`, escala, `enumMap`, `alarmRule`). |
| `tsl-umd` | TSL UMD v3.1 / v5.0 | UDP / TCP (`40001`) | `ITallyDisplay` | `done` | Tramas v3.1 (18B ASCII) y v5.0 (LE ASCII/UTF-16LE + `DLE/STX` `0xFE 0x02`). |
| `nmos-is04-is05` | AMWA NMOS IS-04 v1.3 + IS-05 v1.1 | HTTP/REST + WS (`80` / configurable) | `IRouterControl` | `done` | Query API (`/x-nmos/query/v1.3/...`), suscripciones WebSocket IS-04 con fallback automático a polling, SDP (`manifest_href` + fallback `/transportfile`), `PATCH /staged` (`activate_immediate` + disconnect), alarmas `CONNECTION_LOST` y `NMOS_ROUTE_FAILED`. |
