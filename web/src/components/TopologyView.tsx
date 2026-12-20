import { useEffect, useMemo, useRef, useState } from 'react';
import {
  Background,
  BackgroundVariant,
  Controls,
  Handle,
  MarkerType,
  MiniMap,
  Position,
  ReactFlow,
  addEdge,
  useEdgesState,
  useNodesState,
  type Connection,
  type Edge,
  type Node,
  type NodeProps,
} from '@xyflow/react';
import '@xyflow/react/dist/style.css';
import { apiClient } from '../services/apiClient';
import type { Alarm, ConnectionState, DeviceSummary } from '../types/broadcast';

type NodeHealth = 'connected' | 'warning' | 'critical';

interface DeviceFlowNodeData extends Record<string, unknown> {
  deviceId: string;
  name: string;
  protocol: string;
  endpoint: string;
  connectionState: ConnectionState;
  health: NodeHealth;
  activeAlarms: number;
  criticalAlarms: number;
  warningAlarms: number;
}

type DeviceFlowNode = Node<DeviceFlowNodeData, 'device'>;

interface TopologyViewProps {
  devices: DeviceSummary[];
  alarms: Alarm[];
  onInspectDevice: (deviceId: string) => void;
}

function computeHealth(device: DeviceSummary, deviceAlarms: Alarm[]): {
  health: NodeHealth;
  activeAlarms: number;
  criticalAlarms: number;
  warningAlarms: number;
} {
  let activeAlarms = 0;
  let criticalAlarms = 0;
  let warningAlarms = 0;
  let hasAckedCritical = false;

  for (const alarm of deviceAlarms) {
    if (alarm.state === 'Active') {
      activeAlarms += 1;
      if (alarm.severity === 'Critical') {
        criticalAlarms += 1;
      } else if (alarm.severity === 'Warning') {
        warningAlarms += 1;
      }
    } else if (alarm.state === 'Acked') {
      if (alarm.severity === 'Critical') {
        hasAckedCritical = true;
      } else if (alarm.severity === 'Warning') {
        warningAlarms += 1;
      }
    }
  }

  let health: NodeHealth = 'connected';
  if (
    device.connectionState === 'Disconnected' ||
    device.connectionState === 'Faulted' ||
    criticalAlarms > 0
  ) {
    health = 'critical';
  } else if (
    device.connectionState === 'Connecting' ||
    device.connectionState === 'Reconnecting' ||
    warningAlarms > 0 ||
    hasAckedCritical
  ) {
    health = 'warning';
  }

  return { health, activeAlarms, criticalAlarms, warningAlarms };
}

function defaultGridPosition(index: number): { x: number; y: number } {
  const columns = 3;
  const col = index % columns;
  const row = Math.floor(index / columns);
  return { x: 80 + col * 300, y: 80 + row * 170 };
}

function styleEdge(edge: Edge): Edge {
  return {
    ...edge,
    animated: true,
    type: 'smoothstep',
    style: { stroke: '#58a6ff', strokeWidth: 2 },
    markerEnd: { type: MarkerType.ArrowClosed, color: '#58a6ff' },
  };
}

function DeviceFlowNodeComponent({ data, selected }: NodeProps<DeviceFlowNode>) {
  const badgeClass =
    data.health === 'connected'
      ? 'badge-connected'
      : data.health === 'warning'
        ? 'badge-warning'
        : 'badge-critical';

  return (
    <div
      className={[
        'flow-node',
        `flow-node-${data.health}`,
        selected ? 'flow-node-selected' : '',
      ]
        .filter(Boolean)
        .join(' ')}
    >
      <Handle type="target" position={Position.Left} className="flow-handle" />
      <div className="flow-node-header">
        <span className={`flow-status-dot flow-status-${data.health}`} />
        <span className="flow-node-title">{data.name}</span>
      </div>
      <div className="flow-node-meta mono">
        <span>{data.deviceId}</span>
        <span>·</span>
        <span>{data.protocol}</span>
      </div>
      <div className="flow-node-endpoint mono muted">{data.endpoint}</div>
      <div className="flow-node-footer">
        <span className={`badge ${badgeClass}`}>{data.connectionState}</span>
        {data.activeAlarms > 0 && (
          <span
            className={`badge ${data.criticalAlarms > 0 ? 'badge-critical' : 'badge-warning'}`}
          >
            {data.activeAlarms} alarm{data.activeAlarms === 1 ? '' : 's'}
          </span>
        )}
      </div>
      <Handle type="source" position={Position.Right} className="flow-handle" />
    </div>
  );
}

// Keep nodeTypes at module scope to prevent React Flow from remounting nodes on live updates.
const NODE_TYPES = {
  device: DeviceFlowNodeComponent,
};

export function TopologyView({ devices, alarms, onInspectDevice }: TopologyViewProps) {
  const [nodes, setNodes, onNodesChange] = useNodesState<DeviceFlowNode>([]);
  const [edges, setEdges, onEdgesChange] = useEdgesState<Edge>([]);
  const [loaded, setLoaded] = useState(false);
  const [dirty, setDirty] = useState(false);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [lastSavedAt, setLastSavedAt] = useState<string | null>(null);
  const [selectedNodeId, setSelectedNodeId] = useState<string | null>(null);
  const [selectedEdgeId, setSelectedEdgeId] = useState<string | null>(null);

  const savedPositionsRef = useRef<Map<string, { x: number; y: number }>>(new Map());

  const alarmsByDevice = useMemo(() => {
    const map = new Map<string, Alarm[]>();
    for (const alarm of alarms) {
      let list = map.get(alarm.deviceId);
      if (!list) {
        list = [];
        map.set(alarm.deviceId, list);
      }
      list.push(alarm);
    }
    return map;
  }, [alarms]);

  // Initial load from SQLite via GET /api/topology
  useEffect(() => {
    let cancelled = false;
    setError(null);

    apiClient
      .getTopology()
      .then((layout) => {
        if (cancelled) return;
        const posMap = new Map<string, { x: number; y: number }>();
        for (const n of layout.nodes) {
          posMap.set(n.deviceId, { x: n.x, y: n.y });
        }
        savedPositionsRef.current = posMap;
        setEdges(
          layout.edges.map((e) =>
            styleEdge({
              id: e.id,
              source: e.sourceDeviceId,
              target: e.targetDeviceId,
              label: e.label ?? undefined,
            }),
          ),
        );
        if (layout.updatedAt && new Date(layout.updatedAt).getFullYear() > 1970) {
          setLastSavedAt(layout.updatedAt);
        }
        setLoaded(true);
      })
      .catch((err: unknown) => {
        if (cancelled) return;
        setError(err instanceof Error ? err.message : String(err));
        setLoaded(true);
      });

    return () => {
      cancelled = true;
    };
  }, [setEdges]);

  // Sync live devices & alarm health into nodes while preserving current drag positions.
  useEffect(() => {
    if (!loaded) return;

    setNodes((currentNodes) => {
      const currentPosMap = new Map<string, { x: number; y: number }>();
      for (const node of currentNodes) {
        currentPosMap.set(node.id, node.position);
      }

      return devices.map((device, index) => {
        const position =
          currentPosMap.get(device.id) ??
          savedPositionsRef.current.get(device.id) ??
          defaultGridPosition(index);

        const healthInfo = computeHealth(device, alarmsByDevice.get(device.id) ?? []);

        return {
          id: device.id,
          type: 'device',
          position,
          data: {
            deviceId: device.id,
            name: device.name,
            protocol: device.protocol,
            endpoint: device.endpoint,
            connectionState: device.connectionState,
            ...healthInfo,
          },
        };
      });
    });
  }, [loaded, devices, alarmsByDevice, setNodes]);

  const handleSave = async () => {
    setSaving(true);
    setError(null);
    try {
      const payload = {
        nodes: nodes.map((node) => ({
          deviceId: node.id,
          x: Math.round(node.position.x * 100) / 100,
          y: Math.round(node.position.y * 100) / 100,
        })),
        edges: edges.map((edge) => ({
          id: edge.id,
          sourceDeviceId: edge.source,
          targetDeviceId: edge.target,
          label: typeof edge.label === 'string' ? edge.label : null,
        })),
      };
      const saved = await apiClient.saveTopology(payload);
      const nextPos = new Map<string, { x: number; y: number }>();
      for (const n of saved.nodes) {
        nextPos.set(n.deviceId, { x: n.x, y: n.y });
      }
      savedPositionsRef.current = nextPos;
      setLastSavedAt(saved.updatedAt);
      setDirty(false);
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setSaving(false);
    }
  };

  const handleAutoArrange = () => {
    setNodes((current) =>
      current.map((node, index) => ({
        ...node,
        position: defaultGridPosition(index),
      })),
    );
    setDirty(true);
  };

  const handleRemoveSelectedEdge = () => {
    if (!selectedEdgeId) return;
    setEdges((current) => current.filter((e) => e.id !== selectedEdgeId));
    setSelectedEdgeId(null);
    setDirty(true);
  };

  return (
    <section className="panel topology-panel">
      <div className="panel-header">
        <div>
          <h2>Signal Flow Topology</h2>
          <p className="panel-subtitle">
            Drag devices to arrange, drag right handle to left handle to link signal flow.
            {lastSavedAt ? ` Saved ${new Date(lastSavedAt).toLocaleTimeString()}.` : ''}
          </p>
        </div>

        <div className="alarm-controls">
          <div className="topology-legend">
            <span className="legend-item">
              <span className="flow-status-dot flow-status-connected" /> Connected
            </span>
            <span className="legend-item">
              <span className="flow-status-dot flow-status-warning" /> Warning
            </span>
            <span className="legend-item">
              <span className="flow-status-dot flow-status-critical" /> Critical / Disconnected
            </span>
          </div>

          {selectedNodeId && (
            <button
              type="button"
              className="btn btn-secondary btn-sm"
              onClick={() => onInspectDevice(selectedNodeId)}
            >
              Inspect Device
            </button>
          )}

          {selectedEdgeId && (
            <button
              type="button"
              className="btn btn-secondary btn-sm"
              onClick={handleRemoveSelectedEdge}
            >
              Remove Selected Link
            </button>
          )}

          <button
            type="button"
            className="btn btn-secondary btn-sm"
            onClick={handleAutoArrange}
            disabled={nodes.length === 0}
          >
            Auto Arrange
          </button>

          <button
            type="button"
            className={`btn btn-sm ${dirty ? 'btn-primary' : 'btn-secondary'}`}
            onClick={() => void handleSave()}
            disabled={saving || !loaded}
          >
            {saving ? 'Saving…' : dirty ? 'Save Layout *' : 'Save Layout'}
          </button>
        </div>
      </div>

      {error && <p className="inline-error">{error}</p>}

      <div className="topology-canvas">
        <ReactFlow
          nodes={nodes}
          edges={edges}
          nodeTypes={NODE_TYPES}
          onNodesChange={onNodesChange}
          onEdgesChange={onEdgesChange}
          onNodeDragStop={() => setDirty(true)}
          onEdgesDelete={() => {
            setDirty(true);
            setSelectedEdgeId(null);
          }}
          onConnect={(connection: Connection) => {
            if (!connection.source || !connection.target || connection.source === connection.target) {
              return;
            }
            const newEdge: Edge = styleEdge({
              id: `edge-${connection.source}-${connection.target}-${Date.now()}`,
              source: connection.source,
              target: connection.target,
            });
            setEdges((eds) => addEdge(newEdge, eds));
            setDirty(true);
          }}
          onNodeClick={(_, node) => {
            setSelectedNodeId(node.id);
            setSelectedEdgeId(null);
          }}
          onNodeDoubleClick={(_, node) => onInspectDevice(node.id)}
          onEdgeClick={(_, edge) => {
            setSelectedEdgeId(edge.id);
            setSelectedNodeId(null);
          }}
          onPaneClick={() => {
            setSelectedNodeId(null);
            setSelectedEdgeId(null);
          }}
          fitView
          forceColorMode="dark"
          deleteKeyCode={['Backspace', 'Delete']}
        >
          <Background variant={BackgroundVariant.Dots} gap={18} size={1} color="#2a3545" />
          <Controls />
          <MiniMap
            pannable
            zoomable
            nodeColor={(node) => {
              const health = (node.data as DeviceFlowNodeData | undefined)?.health;
              if (health === 'connected') return '#2ea043';
              if (health === 'warning') return '#d29922';
              return '#f85149';
            }}
          />
        </ReactFlow>
      </div>
    </section>
  );
}
