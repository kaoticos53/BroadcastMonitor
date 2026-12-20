import { useEffect, useRef, useState } from 'react';
import {
  HubConnection,
  HubConnectionBuilder,
  LogLevel,
} from '@microsoft/signalr';
import { API_BASE, getAuthToken } from '../services/apiClient';
import type {
  Alarm,
  AlarmClearedEvent,
  AlarmRaisedEvent,
  ConnectionStateChangedEvent,
  CrosspointChangedEvent,
  ParameterChangedEvent,
  RouterInventoryChangedEvent,
  SignalRStatus,
  TallyChangedEvent,
} from '../types/broadcast';

export interface MonitoringHubHandlers {
  onParameterChanged?: (event: ParameterChangedEvent) => void;
  onAlarmRaised?: (event: AlarmRaisedEvent) => void;
  onAlarmCleared?: (event: AlarmClearedEvent) => void;
  onAlarmAcknowledged?: (alarm: Alarm) => void;
  onCrosspointChanged?: (event: CrosspointChangedEvent) => void;
  onRouterInventoryChanged?: (event: RouterInventoryChangedEvent) => void;
  onTallyChanged?: (event: TallyChangedEvent) => void;
  onConnectionStateChanged?: (event: ConnectionStateChangedEvent) => void;
  onReconnected?: () => void;
}

export interface MonitoringHubState {
  status: SignalRStatus;
  lastEventAt: string | null;
  lastError: string | null;
}

export function useMonitoringHub(
  handlers: MonitoringHubHandlers,
  authToken?: string | null,
): MonitoringHubState {
  const [status, setStatus] = useState<SignalRStatus>('connecting');
  const [lastEventAt, setLastEventAt] = useState<string | null>(null);
  const [lastError, setLastError] = useState<string | null>(null);
  const handlersRef = useRef(handlers);
  handlersRef.current = handlers;

  useEffect(() => {
    let disposed = false;

    const connection: HubConnection = new HubConnectionBuilder()
      .withUrl(`${API_BASE}/hubs/monitoring`, {
        accessTokenFactory: () => getAuthToken() ?? '',
      })
      .withAutomaticReconnect([0, 1000, 2000, 5000, 10000])
      .configureLogging(LogLevel.Warning)
      .build();

    const markEvent = (timestamp?: string) => {
      if (!disposed) {
        setLastEventAt(timestamp ?? new Date().toISOString());
      }
    };

    connection.on('ParameterChanged', (event: ParameterChangedEvent) => {
      markEvent(event.occurredAt);
      handlersRef.current.onParameterChanged?.(event);
    });

    connection.on('AlarmRaised', (event: AlarmRaisedEvent) => {
      markEvent(event.occurredAt);
      handlersRef.current.onAlarmRaised?.(event);
    });

    connection.on('AlarmCleared', (event: AlarmClearedEvent) => {
      markEvent(event.occurredAt);
      handlersRef.current.onAlarmCleared?.(event);
    });

    connection.on('AlarmAcknowledged', (alarm: Alarm) => {
      markEvent(alarm.ackedAt ?? undefined);
      handlersRef.current.onAlarmAcknowledged?.(alarm);
    });

    connection.on('CrosspointChanged', (event: CrosspointChangedEvent) => {
      markEvent(event.occurredAt);
      handlersRef.current.onCrosspointChanged?.(event);
    });

    connection.on('RouterInventoryChanged', (event: RouterInventoryChangedEvent) => {
      markEvent(event.occurredAt);
      handlersRef.current.onRouterInventoryChanged?.(event);
    });

    connection.on('TallyChanged', (event: TallyChangedEvent) => {
      markEvent(event.occurredAt);
      handlersRef.current.onTallyChanged?.(event);
    });

    connection.on('ConnectionStateChanged', (event: ConnectionStateChangedEvent) => {
      markEvent(event.occurredAt);
      handlersRef.current.onConnectionStateChanged?.(event);
    });

    connection.onreconnecting((err) => {
      if (disposed) return;
      setStatus('reconnecting');
      setLastError(err?.message ?? 'Connection lost. Reconnecting...');
    });

    connection.onreconnected(() => {
      if (disposed) return;
      setStatus('connected');
      setLastError(null);
      handlersRef.current.onReconnected?.();
    });

    connection.onclose((err) => {
      if (disposed) return;
      setStatus('disconnected');
      if (err) {
        setLastError(err.message);
      }
    });

    setStatus('connecting');
    connection
      .start()
      .then(() => {
        if (!disposed) {
          setStatus('connected');
          setLastError(null);
        }
      })
      .catch((err: unknown) => {
        if (!disposed) {
          setStatus('disconnected');
          setLastError(err instanceof Error ? err.message : String(err));
        }
      });

    return () => {
      disposed = true;
      void connection.stop();
    };
  }, [authToken]);

  return { status, lastEventAt, lastError };
}
