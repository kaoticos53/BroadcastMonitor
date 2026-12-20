# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-20
- **Rama / HEAD base**: `master` (`f060cd8` + histórico/gráficas `recharts` + Matriz XY + Sinóptico `@xyflow/react` y `GET/PUT /api/topology`, sin commit todavía)
- **Estado general**: UI operativa completa en modo oscuro (`Operations` con parámetros, gráficas `recharts`, Matriz XY interactiva y consola de alarmas + `Signal Flow` con `@xyflow/react` en tiempo real vía SignalR).

## Última Verificación Conocida
- `dotnet build BroadcastMonitor.sln`: **0 advertencias, 0 errores** (9 proyectos).
- `dotnet test BroadcastMonitor.sln --no-build`: **76/76 superadas** (0 fallidas, 0 omitidas, 3 s).
- `npm run build --prefix web`: **exit 0** (`tsc -b && vite build`, `recharts` + `@xyflow/react` v13; solo 2 avisos benignos `/*#__PURE__*/` de Rollup en `@microsoft/signalr`).
- Auditoría `AGENTS.md`: **0** OIDs `1.3.6.1` en `.cs`; **0** sockets/`ITransport` en `Broadcast.Api`.

## Capacidades Implementadas
- Dominio canónico (`Broadcast.Core`): incluye `TelemetrySample`, `AlarmHistoryEntry`, `TopologyNodePosition`, `TopologyEdge`, `TopologyLayout`.
- Contratos ISP (`Broadcast.Contracts`): incluye `AlarmAcknowledgedEvent`, `ITelemetryHistoryRepository`, `IAlarmHistoryRepository`, `ITopologyRepository`.
- Transportes TCP, UDP, Serial y SNMP con backoff exponencial (`Broadcast.Transports`).
- Codecs puros (`Broadcast.Protocols`): Blackmagic `VideohubCodec`, `SnmpProfileParser`/`Mapper`, y binario Pro-Bel `Swp08Codec`.
- Drivers (`Broadcast.Drivers`): `VideohubDriver`, `Swp08Driver`, `SnmpDeviceDriver`, `SnmpGenericDriver`, `SimulatedRouterDriver`, `SimulatedTelemetryDriver`.
- Infraestructura: `AppDbContext` (`DeviceConfigurations`, `TelemetrySamples`, `AlarmHistory`, `TopologyLayouts`), `TelemetryRecorderService`, `RetentionCleanupService`, `DriverFactory`, `InMemoryEventBus`, `PollingScheduler`.
- API + SignalR (`Broadcast.Api`): `/api/devices/{id}/history`, `/api/alarms/history`, `GET/PUT /api/topology`.
- UI React (`web/`): `DeviceDetailPanel.tsx` (`recharts` `15m`/`1h`/`24h` + `Alarm History`), `RouterMatrixPanel.tsx` (Matriz XY interactiva + modo tabla + filtros rápidos), `TopologyView.tsx` (`@xyflow/react` con nodos arrastrables, enlaces y coloración en tiempo real).

## Próximos Pasos Candidatos
1. Hacer commit de los cambios pendientes (histórico/`recharts` + Matriz XY + topología `@xyflow/react`) si el usuario lo confirma.
2. Añadir un simulador TCP para SW-P-08 en `tools/Broadcast.Simulators` si se desea probar sin hardware.
3. Añadir nuevos protocolos solo tras aportar su especificación oficial.
