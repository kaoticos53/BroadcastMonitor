import { useEffect, useState } from 'react';
import type { SimulatorDaemonInstance, SimulatorFaultPayload } from '../../types/broadcast';

interface SimulatorFaultBarProps {
  instance: SimulatorDaemonInstance;
  canOperate: boolean;
  onApplyFault: (payload: SimulatorFaultPayload) => Promise<void>;
}

export function SimulatorFaultBar({ instance, canOperate, onApplyFault }: SimulatorFaultBarProps) {
  const [latencyDraft, setLatencyDraft] = useState(instance.extraLatencyMs);

  useEffect(() => {
    setLatencyDraft(instance.extraLatencyMs);
  }, [instance.id, instance.extraLatencyMs]);

  return (
    <section className="panel fault-bar" aria-label="Fault injector">
      <div className="fault-bar-row">
        <span className="fault-bar-title">Fault Injector</span>

        {instance.isListening ? (
          <button
            type="button"
            className="btn btn-secondary btn-sm"
            disabled={!canOperate}
            onClick={() => void onApplyFault({ faultType: 'drop_connection' })}
          >
            Drop Socket
          </button>
        ) : (
          <button
            type="button"
            className="btn btn-primary btn-sm"
            disabled={!canOperate}
            onClick={() => void onApplyFault({ faultType: 'resume' })}
          >
            Resume Listener
          </button>
        )}

        <button
          type="button"
          className={`btn btn-sm ${instance.forceNak ? 'btn-danger' : 'btn-secondary'}`}
          disabled={!canOperate}
          onClick={() =>
            void onApplyFault({ faultType: 'force_nak', enabled: !instance.forceNak })
          }
        >
          Force NAK
        </button>

        <button
          type="button"
          className={`btn btn-sm ${instance.timeoutNoAck ? 'btn-danger' : 'btn-secondary'}`}
          disabled={!canOperate}
          onClick={() =>
            void onApplyFault({ faultType: 'timeout_no_ack', enabled: !instance.timeoutNoAck })
          }
        >
          Timeout (No ACK)
        </button>

        <label className="fault-inline-control">
          <span>Latency</span>
          <input
            type="range"
            min={0}
            max={2000}
            step={50}
            value={latencyDraft}
            disabled={!canOperate}
            onChange={(e) => setLatencyDraft(Number(e.target.value))}
          />
          <span className="mono">{latencyDraft}ms</span>
          <button
            type="button"
            className="btn btn-secondary btn-sm"
            disabled={!canOperate}
            onClick={() => void onApplyFault({ faultType: 'latency', latencyMs: latencyDraft })}
          >
            Apply
          </button>
        </label>

        <label className="fault-inline-control">
          <span>Loss</span>
          <select
            aria-label="Packet loss percent"
            value={instance.packetLossPercent}
            disabled={!canOperate}
            onChange={(e) =>
              void onApplyFault({ faultType: 'packet_loss', percent: Number(e.target.value) })
            }
          >
            <option value={0}>0%</option>
            <option value={25}>25%</option>
            <option value={50}>50%</option>
            <option value={100}>100%</option>
          </select>
        </label>

        <button
          type="button"
          className="btn btn-secondary btn-sm"
          disabled={!canOperate}
          onClick={() => void onApplyFault({ faultType: 'clear' })}
        >
          Clear All
        </button>
      </div>
    </section>
  );
}
