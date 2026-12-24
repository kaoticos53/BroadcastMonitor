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
  AutomationRuleTriggeredEvent,
  ConnectionStateChangedEvent,
  CrosspointChangedEvent,
  IntercomStateChangedEvent,
  MediaRecorderStateChangedEvent,
  ParameterChangedEvent,
  PortLabelChangedEvent,
  RouterConfigurationChangedEvent,
  RouterInventoryChangedEvent,
  SignalEssenceChangedEvent,
  SignalRStatus,
  SwitcherStateChangedEvent,
  TallyChangedEvent,
  TopologyUpdatedEvent,
} from '../types/broadcast';

export interface MonitoringHubHandlers {
  onParameterChanged?: (event: ParameterChangedEvent) => void;
  onAlarmRaised?: (event: AlarmRaisedEvent) => void;
  onAlarmCleared?: (event: AlarmClearedEvent) => void;
  onAlarmAcknowledged?: (alarm: Alarm) => void;
  onCrosspointChanged?: (event: CrosspointChangedEvent) => void;
  onRouterInventoryChanged?: (event: RouterInventoryChangedEvent) => void;
  onRouterConfigurationChanged?: (event: RouterConfigurationChangedEvent) => void;
  onTallyChanged?: (event: TallyChangedEvent) => void;
  onConnectionStateChanged?: (event: ConnectionStateChangedEvent) => void;
  onTopologyUpdated?: (event: TopologyUpdatedEvent) => void;
  onSwitcherStateChanged?: (event: SwitcherStateChangedEvent) => void;
  onMediaRecorderStateChanged?: (event: MediaRecorderStateChangedEvent) => void;
  onSignalEssenceChanged?: (event: SignalEssenceChangedEvent) => void;
  onAutomationRuleTriggered?: (event: AutomationRuleTriggeredEvent) => void;
  onPortLabelChanged?: (event: PortLabelChangedEvent) => void;
  onIntercomStateChanged?: (event: IntercomStateChangedEvent) => void;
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

    connection.on('RouterConfigurationChanged', (event: RouterConfigurationChangedEvent) => {
      markEvent(event.occurredAt);
      handlersRef.current.onRouterConfigurationChanged?.(event);
    });

    connection.on('TallyChanged', (event: TallyChangedEvent) => {
      markEvent(event.occurredAt);
      handlersRef.current.onTallyChanged?.(event);
    });

    connection.on('ConnectionStateChanged', (event: ConnectionStateChangedEvent) => {
      markEvent(event.occurredAt);
      handlersRef.current.onConnectionStateChanged?.(event);
    });

    connection.on('TopologyUpdated', (event: TopologyUpdatedEvent) => {
      markEvent(event.updatedAt);
      handlersRef.current.onTopologyUpdated?.(event);
    });

    connection.on('SwitcherStateChanged', (event: SwitcherStateChangedEvent) => {
      markEvent(event.occurredAt);
      handlersRef.current.onSwitcherStateChanged?.(event);
    });

    connection.on('MediaRecorderStateChanged', (event: MediaRecorderStateChangedEvent) => {
      markEvent(event.occurredAt);
      handlersRef.current.onMediaRecorderStateChanged?.(event);
    });

    connection.on('SignalEssenceChanged', (event: SignalEssenceChangedEvent) => {
      markEvent(event.occurredAt);
      handlersRef.current.onSignalEssenceChanged?.(event);
    });

    connection.on('AutomationRuleTriggered', (event: AutomationRuleTriggeredEvent) => {
      markEvent(event.occurredAt);
      handlersRef.current.onAutomationRuleTriggered?.(event);
    });

    connection.on('PortLabelChanged', (event: PortLabelChangedEvent) => {
      markEvent(event.occurredAt);
      handlersRef.current.onPortLabelChanged?.(event);
    });

    connection.on('IntercomStateChanged', (event: IntercomStateChangedEvent) => {
      markEvent(event.occurredAt);
      handlersRef.current.onIntercomStateChanged?.(event);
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
