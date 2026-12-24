import type { AnyFlowNode } from '../components/topology/types';
import type { SignalEssence, TopologyEdge, TopologyNodePosition, TopologyViewLevel } from '../types/broadcast';
import { buildOrthogonalWirePath, computeBusLayoutMeta, resolveWireLabel, type NodeRect } from './busRouting';
import { SIGNAL_TYPES, getSignalTypeStyle } from './signalPalette';

export interface CableScheduleOptions {
  sheetName: string;
  edges: TopologyEdge[];
  nodesById: Map<string, TopologyNodePosition>;
  edgeSignals: Record<string, SignalEssence | null>;
}

export interface TopologySvgExportOptions {
  sheetName: string;
  sheetId: string;
  viewLevel: TopologyViewLevel;
  nodes: AnyFlowNode[];
  edges: TopologyEdge[];
  nodePositionsById: Map<string, TopologyNodePosition>;
  busEnabled: boolean;
}

function escapeCsvCell(value: string | number | null | undefined): string {
  const str = value === null || value === undefined ? '' : String(value);
  if (/[",\r\n]/.test(str)) {
    return `"${str.replace(/"/g, '""')}"`;
  }
  return str;
}

function escapeXml(value: string | number | null | undefined): string {
  const str = value === null || value === undefined ? '' : String(value);
  return str
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;')
    .replace(/'/g, '&apos;');
}

export function sanitizeExportFileName(name: string): string {
  return (
    name
      .trim()
      .toLowerCase()
      .replace(/[^a-z0-9_-]+/g, '-')
      .replace(/^-+|-+$/g, '') || 'signal-flow'
  );
}

export function buildCableScheduleCsv(options: CableScheduleOptions): string {
  const header = [
    'WireTag',
    'SignalType',
    'Protocol',
    'BusGroup',
    'SourceDevice',
    'SourceRack',
    'SourcePatch',
    'SourcePort',
    'TargetDevice',
    'TargetRack',
    'TargetPatch',
    'TargetPort',
    'LiveSignal',
    'Label',
  ];

  const rows = options.edges.map((edge, idx) => {
    const srcNode = options.nodesById.get(edge.sourceDeviceId);
    const dstNode = options.nodesById.get(edge.targetDeviceId);
    const wireTag = resolveWireLabel(edge, idx);
    const srcPort =
      edge.sourceBoundaryPortId ??
      (edge.sourcePortIndex !== null && edge.sourcePortIndex !== undefined
        ? `OUT ${edge.sourcePortIndex + 1}`
        : '');
    const dstPort =
      edge.targetBoundaryPortId ??
      (edge.targetPortIndex !== null && edge.targetPortIndex !== undefined
        ? `IN ${edge.targetPortIndex + 1}`
        : '');
    const liveSignal = options.edgeSignals[edge.id]?.signalName ?? '';

    return [
      wireTag,
      getSignalTypeStyle(edge.signalType).label,
      edge.protocolName ?? '',
      edge.busGroupId ?? '',
      srcNode?.label || edge.sourceDeviceId,
      srcNode?.rackLocation ?? '',
      srcNode?.patchPanelRef ?? '',
      srcPort,
      dstNode?.label || edge.targetDeviceId,
      dstNode?.rackLocation ?? '',
      dstNode?.patchPanelRef ?? '',
      dstPort,
      liveSignal,
      edge.label ?? '',
    ]
      .map(escapeCsvCell)
      .join(',');
  });

  // UTF-8 BOM so Excel opens Spanish characters cleanly
  return `\uFEFF${[header.join(','), ...rows].join('\r\n')}`;
}

function estimateExportNodeSize(
  kind: AnyFlowNode['data']['kind'],
  inputCount: number,
  outputCount: number,
  boundaryCount: number,
  roomWidth?: number,
  roomHeight?: number,
): { width: number; height: number } {
  if (kind === 'Group') {
    return { width: roomWidth ?? 460, height: roomHeight ?? 320 };
  }
  if (kind === 'OffPageConnector') {
    return { width: 220, height: 52 };
  }
  if (kind === 'Subsystem') {
    const rows = Math.max(2, boundaryCount);
    return { width: 280, height: 84 + rows * 22 };
  }
  const rows = Math.max(1, inputCount, outputCount);
  return { width: 320, height: 88 + Math.min(rows, 24) * 18 };
}

export function buildTopologySvgString(options: TopologySvgExportOptions): string {
  const nodeRects = new Map<string, NodeRect>();
  for (const n of options.nodes) {
    const size = estimateExportNodeSize(
      n.data.kind,
      n.data.inputPorts.length,
      n.data.outputPorts.length,
      n.data.boundaryPorts?.length ?? 0,
      n.data.roomWidth,
      n.data.roomHeight,
    );
    const meta = options.nodePositionsById.get(n.id);
    nodeRects.set(n.id, {
      id: n.id,
      x: n.position.x,
      y: n.position.y,
      width: n.measured?.width ?? size.width,
      height: n.measured?.height ?? size.height,
      groupId: meta?.groupId ?? null,
    });
  }

  let minX = 0;
  let minY = 0;
  let maxX = 1100;
  let maxY = 720;

  if (nodeRects.size > 0) {
    minX = Infinity;
    minY = Infinity;
    maxX = -Infinity;
    maxY = -Infinity;
    for (const r of nodeRects.values()) {
      minX = Math.min(minX, r.x - 80);
      minY = Math.min(minY, r.y - 60);
      maxX = Math.max(maxX, r.x + r.width + 80);
      maxY = Math.max(maxY, r.y + r.height + 130);
    }
  }

  const width = Math.max(900, Math.round(maxX - minX));
  const height = Math.max(600, Math.round(maxY - minY));
  const busMap = computeBusLayoutMeta(options.edges, nodeRects, {
    busEnabled: options.busEnabled && options.viewLevel !== 'Macro',
    laneSpacing: 16,
  });

  const parts: string[] = [];
  parts.push(
    `<svg xmlns="http://www.w3.org/2000/svg" viewBox="${minX} ${minY} ${width} ${height}" width="${width}" height="${height}" style="background:#0d1117;font-family:Inter,Segoe UI,Arial,sans-serif;">`,
  );

  // Subtle CAD grid
  parts.push(
    `<defs><pattern id="cad-grid" width="24" height="24" patternUnits="userSpaceOnUse"><path d="M 24 0 L 0 0 0 24" fill="none" stroke="#161f2c" stroke-width="1"/></pattern></defs>`,
  );
  parts.push(`<rect x="${minX}" y="${minY}" width="${width}" height="${height}" fill="url(#cad-grid)"/>`);

  // 1. Rooms (Groups) first
  for (const n of options.nodes) {
    if (n.data.kind !== 'Group') continue;
    const rect = nodeRects.get(n.id)!;
    parts.push(
      `<g><rect x="${rect.x}" y="${rect.y}" width="${rect.width}" height="${rect.height}" rx="8" fill="rgba(15,23,42,0.45)" stroke="#334155" stroke-width="1.5" stroke-dasharray="6 4"/>`,
    );
    parts.push(
      `<text x="${rect.x + 12}" y="${rect.y + 20}" fill="#94a3b8" font-size="12" font-weight="700">${escapeXml(n.data.name)}</text></g>`,
    );
  }

  // 2. Wires / Buses
  options.edges.forEach((edge, idx) => {
    const srcRect = nodeRects.get(edge.sourceDeviceId);
    const dstRect = nodeRects.get(edge.targetDeviceId);
    if (!srcRect || !dstRect) return;

    const sx = srcRect.x + srcRect.width;
    const sy = srcRect.y + srcRect.height / 2;
    const tx = dstRect.x;
    const ty = dstRect.y + dstRect.height / 2;
    const sigStyle = getSignalTypeStyle(edge.signalType);
    const busMeta = busMap.get(edge.id);

    const { path } = buildOrthogonalWirePath(sx, sy, tx, ty, busMeta);

    const wireTag = resolveWireLabel(edge, idx);
    parts.push(`<path d="${path}" fill="none" stroke="${sigStyle.stroke}" stroke-width="${sigStyle.strokeWidth}" />`);
    parts.push(
      `<rect x="${sx + 10}" y="${sy - 9}" width="${Math.max(42, wireTag.length * 6.5 + 8)}" height="16" rx="3" fill="#0d1117" stroke="${sigStyle.stroke}" stroke-width="1"/>`,
    );
    parts.push(
      `<text x="${sx + 14}" y="${sy + 3}" fill="#f8fafc" font-size="10" font-family="monospace">${escapeXml(wireTag)}</text>`,
    );
  });

  // 3. Equipment / Subsystems / OffPage / Virtual nodes
  for (const n of options.nodes) {
    if (n.data.kind === 'Group') continue;
    const rect = nodeRects.get(n.id)!;
    const stroke =
      n.data.kind === 'Subsystem'
        ? '#38bdf8'
        : n.data.kind === 'OffPageConnector'
          ? getSignalTypeStyle(n.data.signalType).stroke
          : '#475569';

    parts.push(`<g>`);
    parts.push(
      `<rect x="${rect.x}" y="${rect.y}" width="${rect.width}" height="${rect.height}" rx="6" fill="#131b26" stroke="${stroke}" stroke-width="1.6"/>`,
    );
    parts.push(
      `<rect x="${rect.x}" y="${rect.y}" width="${rect.width}" height="28" rx="6" fill="#1e293b"/>`,
    );
    parts.push(
      `<text x="${rect.x + 10}" y="${rect.y + 18}" fill="#f8fafc" font-size="12" font-weight="700">${escapeXml(n.data.name)}</text>`,
    );

    if (n.data.rackLocation || n.data.patchPanelRef) {
      const loc = [n.data.rackLocation, n.data.patchPanelRef].filter(Boolean).join(' · ');
      parts.push(
        `<text x="${rect.x + rect.width - 10}" y="${rect.y + 18}" text-anchor="end" fill="#93c5fd" font-size="10" font-family="monospace">${escapeXml(loc)}</text>`,
      );
    }

    // Ports
    const inPorts = n.data.inputPorts ?? [];
    const outPorts = n.data.outputPorts ?? [];
    const maxRows = Math.max(inPorts.length, outPorts.length);
    for (let i = 0; i < Math.min(maxRows, 24); i++) {
      const py = rect.y + 44 + i * 18;
      if (py > rect.y + rect.height - 26) break;
      const inp = inPorts[i];
      const outp = outPorts[i];
      if (inp) {
        parts.push(`<circle cx="${rect.x}" cy="${py}" r="3.5" fill="#38bdf8"/>`);
        parts.push(
          `<text x="${rect.x + 8}" y="${py + 3}" fill="#cbd5e1" font-size="9.5" font-family="monospace">${escapeXml(`${inp.index + 1} ${inp.label}`)}</text>`,
        );
      }
      if (outp) {
        parts.push(`<circle cx="${rect.x + rect.width}" cy="${py}" r="3.5" fill="#22c55e"/>`);
        parts.push(
          `<text x="${rect.x + rect.width - 8}" y="${py + 3}" text-anchor="end" fill="#cbd5e1" font-size="9.5" font-family="monospace">${escapeXml(`${outp.label} ${outp.index + 1}`)}</text>`,
        );
      }
    }

    if (n.data.brand || n.data.model) {
      const footer = [n.data.brand, n.data.model].filter(Boolean).join(' | ');
      parts.push(
        `<text x="${rect.x + 10}" y="${rect.y + rect.height - 8}" fill="#94a3b8" font-size="9.5" font-family="monospace">${escapeXml(footer)}</text>`,
      );
    }
    parts.push(`</g>`);
  }

  // 4. Broadcast Engineering Title Block (Cajetín) at bottom-right
  const boxW = 340;
  const boxH = 82;
  const bx = minX + width - boxW - 18;
  const by = minY + height - boxH - 18;
  parts.push(
    `<g><rect x="${bx}" y="${by}" width="${boxW}" height="${boxH}" rx="4" fill="#0f172a" stroke="#475569" stroke-width="1.5"/>`,
  );
  parts.push(
    `<text x="${bx + 12}" y="${by + 20}" fill="#f8fafc" font-size="12" font-weight="700">BROADCAST MONITOR · SIGNAL FLOW</text>`,
  );
  parts.push(
    `<text x="${bx + 12}" y="${by + 38}" fill="#93c5fd" font-size="10.5" font-family="monospace">Hoja: ${escapeXml(options.sheetName)} (${escapeXml(options.sheetId)}) · ${escapeXml(options.viewLevel)}</text>`,
  );
  parts.push(
    `<text x="${bx + 12}" y="${by + 54}" fill="#94a3b8" font-size="9.5" font-family="monospace">Fecha: ${new Date().toISOString().slice(0, 10)} · Cables: ${options.edges.length}</text>`,
  );
  let lx = bx + 12;
  for (const sig of SIGNAL_TYPES.slice(0, 5)) {
    const st = getSignalTypeStyle(sig);
    parts.push(`<rect x="${lx}" y="${by + 63}" width="8" height="8" rx="1" fill="${st.stroke}"/>`);
    parts.push(`<text x="${lx + 11}" y="${by + 70}" fill="#cbd5e1" font-size="8.5">${escapeXml(st.label)}</text>`);
    lx += 64;
  }
  parts.push(`</g></svg>`);

  return parts.join('');
}

export function downloadTextFile(filename: string, content: string, mimeType: string): void {
  const blob = new Blob([content], { type: mimeType });
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url;
  a.download = filename;
  document.body.appendChild(a);
  a.click();
  document.body.removeChild(a);
  URL.revokeObjectURL(url);
}

export function printTopologySvg(svgContent: string, title: string): void {
  const win = window.open('', '_blank', 'noopener,noreferrer');
  if (!win) return;
  win.document.write(
    `<!DOCTYPE html><html><head><title>${escapeXml(title)}</title><style>@page{size:landscape;margin:8mm;}body{margin:0;background:#0d1117;display:flex;align-items:center;justify-content:center;}svg{max-width:100%;height:auto;}</style></head><body>${svgContent}</body></html>`,
  );
  win.document.close();
  win.focus();
  win.print();
}
