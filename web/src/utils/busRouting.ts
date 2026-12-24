import type { TopologyEdge } from '../types/broadcast';
import { getSignalTypeStyle } from './signalPalette';

export interface NodeRect {
  id: string;
  x: number;
  y: number;
  width: number;
  height: number;
  groupId?: string | null;
}

export interface Point2D {
  x: number;
  y: number;
}

export interface WireTagRect {
  edgeId: string;
  side: 'source' | 'target';
  nodeId: string;
  label: string;
  x: number;
  y: number;
  width: number;
  height: number;
  idealY: number;
  leaderStartY?: number;
}

export interface RoutedWireResult {
  edgeId: string;
  wireLabel: string;
  busKey: string;
  isBusMember: boolean;
  isTrunkOwner: boolean;
  busMemberCount: number;
  fullPath: string;
  entryPath: string;
  trunkPath: string;
  exitPath: string;
  trunkCenter?: Point2D;
  sourceStubEnd: Point2D;
  targetStubStart: Point2D;
  sourceTag: WireTagRect;
  targetTag: WireTagRect;
}

export interface BusRoutingOptions {
  busEnabled: boolean;
  chamferSize?: number;
  laneSpacing?: number;
  stubMinLength?: number;
}

const TAG_HEIGHT = 16;
const TAG_PAD_X = 8;
const CHAR_WIDTH = 6.2;
const NODE_CLEARANCE = 10;

export function estimateTagWidth(label: string): number {
  return Math.max(40, Math.ceil(label.length * CHAR_WIDTH + TAG_PAD_X * 2));
}

export function resolveWireLabel(edge: TopologyEdge, index: number): string {
  const manual = edge.wireLabel?.trim();
  if (manual) return manual;
  const style = getSignalTypeStyle(edge.signalType);
  return `${String(index + 1).padStart(2, '0')}-${style.wirePrefix}`;
}

export function computeBusKey(
  edge: TopologyEdge,
  nodeRects: Map<string, NodeRect>,
): string {
  if (edge.busGroupId && edge.busGroupId.trim().length > 0) {
    return `explicit:${edge.busGroupId.trim()}`;
  }
  const srcRect = nodeRects.get(edge.sourceDeviceId);
  const dstRect = nodeRects.get(edge.targetDeviceId);
  const srcZone = srcRect?.groupId || edge.sourceDeviceId;
  const dstZone = dstRect?.groupId || edge.targetDeviceId;
  const family = getSignalTypeStyle(edge.signalType).family;
  return `auto:${srcZone}->${dstZone}:${family}`;
}

export interface WireTagRequest {
  edgeId: string;
  side: 'source' | 'target';
  nodeId: string;
  label: string;
  anchorX: number;
  anchorY: number;
  stubLimitX: number;
}

/**
 * Places wire tags along source/target horizontal stubs without bounding-box overlap.
 * 1) Staggers adjacent dense tags horizontally across up to 3 columns on the same wire Y.
 * 2) Applies greedy Y-relaxation with leader tick if tags still share the exact same lane and Y.
 * 3) Respects >= NODE_CLEARANCE from the attached node edge.
 */
export function resolveWireTagPositions(
  requests: WireTagRequest[],
  nodeRects: Map<string, NodeRect>,
): Map<string, WireTagRect> {
  const result = new Map<string, WireTagRect>();
  const byNodeSide = new Map<string, WireTagRequest[]>();

  for (const req of requests) {
    const key = `${req.nodeId}|${req.side}`;
    const list = byNodeSide.get(key) ?? [];
    list.push(req);
    byNodeSide.set(key, list);
  }

  for (const group of byNodeSide.values()) {
    group.sort((a, b) =>
      a.anchorY !== b.anchorY ? a.anchorY - b.anchorY : a.edgeId.localeCompare(b.edgeId),
    );

    const placed: WireTagRect[] = [];
    const laneBottomY: number[] = [-Infinity, -Infinity, -Infinity];
    const laneStepX = 76;

    for (const req of group) {
      const width = estimateTagWidth(req.label);
      const height = TAG_HEIGHT;
      const node = nodeRects.get(req.nodeId);
      const isRightSide = req.side === 'source';

      // Choose the closest lane whose last tag clears this Y vertically (staggering).
      let chosenLane = -1;
      for (let lane = 0; lane < 3; lane++) {
        if (req.anchorY - height / 2 >= laneBottomY[lane] + 2) {
          chosenLane = lane;
          break;
        }
      }

      if (chosenLane === -1) {
        // Fallback: pick lane with smallest bottom Y and relax vertically.
        chosenLane = 0;
        for (let lane = 1; lane < 3; lane++) {
          if (laneBottomY[lane] < laneBottomY[chosenLane]) {
            chosenLane = lane;
          }
        }
      }

      const rawY = Math.max(req.anchorY, laneBottomY[chosenLane] + height / 2 + 2);
      const y = Number.isFinite(rawY) ? rawY : req.anchorY;
      laneBottomY[chosenLane] = y + height / 2;

      const offset = NODE_CLEARANCE + chosenLane * laneStepX;
      let x = isRightSide
        ? req.anchorX + offset + width / 2
        : req.anchorX - offset - width / 2;

      // Keep clear of node border when possible.
      if (node) {
        if (isRightSide) {
          const minCenter = node.x + node.width + NODE_CLEARANCE + width / 2;
          if (x < minCenter) x = minCenter;
        } else {
          const maxCenter = node.x - NODE_CLEARANCE - width / 2;
          if (x > maxCenter) x = maxCenter;
        }
      }

      const rect: WireTagRect = {
        edgeId: req.edgeId,
        side: req.side,
        nodeId: req.nodeId,
        label: req.label,
        x: Math.round(x * 10) / 10,
        y: Math.round(y * 10) / 10,
        width,
        height,
        idealY: req.anchorY,
        leaderStartY: Math.abs(y - req.anchorY) > 1 ? req.anchorY : undefined,
      };

      // Final safety pass against already-placed tags in the same node+side.
      for (let guard = 0; guard < 12; guard++) {
        const collision = placed.find(
          (p) =>
            Math.abs(rect.x - p.x) < (rect.width + p.width) / 2 + 2 &&
            Math.abs(rect.y - p.y) < (rect.height + p.height) / 2 + 2,
        );
        if (!collision) break;
        rect.y = Math.round((collision.y + (collision.height + rect.height) / 2 + 2) * 10) / 10;
        rect.leaderStartY = req.anchorY;
        laneBottomY[chosenLane] = Math.max(laneBottomY[chosenLane], rect.y + rect.height / 2);
      }

      placed.push(rect);
      result.set(`${req.edgeId}|${req.side}`, rect);
    }
  }

  return result;
}

function buildOrthogonalPathWithChamfer(
  points: Point2D[],
  chamfer: number,
): string {
  if (points.length === 0) return '';
  if (points.length === 1) return `M ${points[0].x} ${points[0].y}`;

  const cmds: string[] = [`M ${points[0].x} ${points[0].y}`];
  for (let i = 1; i < points.length - 1; i++) {
    const prev = points[i - 1];
    const curr = points[i];
    const next = points[i + 1];

    const dx1 = curr.x - prev.x;
    const dy1 = curr.y - prev.y;
    const len1 = Math.hypot(dx1, dy1);
    const dx2 = next.x - curr.x;
    const dy2 = next.y - curr.y;
    const len2 = Math.hypot(dx2, dy2);

    const c = Math.min(chamfer, len1 / 2, len2 / 2);
    if (c <= 0.5 || (Math.abs(dx1) < 0.1 && Math.abs(dx2) < 0.1) || (Math.abs(dy1) < 0.1 && Math.abs(dy2) < 0.1)) {
      cmds.push(`L ${curr.x} ${curr.y}`);
      continue;
    }

    const p1x = curr.x - (dx1 / len1) * c;
    const p1y = curr.y - (dy1 / len1) * c;
    const p2x = curr.x + (dx2 / len2) * c;
    const p2y = curr.y + (dy2 / len2) * c;
    cmds.push(`L ${p1x} ${p1y} L ${p2x} ${p2y}`);
  }

  const last = points[points.length - 1];
  cmds.push(`L ${last.x} ${last.y}`);
  return cmds.join(' ');
}

export interface EdgeAnchorPair {
  source: Point2D;
  target: Point2D;
}

export function computeBusRouting(
  edges: TopologyEdge[],
  nodeRects: Map<string, NodeRect>,
  anchors: Map<string, EdgeAnchorPair>,
  options: BusRoutingOptions = { busEnabled: true },
): Map<string, RoutedWireResult> {
  const chamfer = options.chamferSize ?? 6;
  const laneSpacing = options.laneSpacing ?? 14;
  const stubMin = options.stubMinLength ?? 58;

  const wireLabels = new Map<string, string>();
  const keyByEdge = new Map<string, string>();
  const membersByKey = new Map<string, TopologyEdge[]>();

  edges.forEach((edge, idx) => {
    wireLabels.set(edge.id, resolveWireLabel(edge, idx));
    const key = options.busEnabled ? computeBusKey(edge, nodeRects) : `single:${edge.id}`;
    keyByEdge.set(edge.id, key);
    const list = membersByKey.get(key) ?? [];
    list.push(edge);
    membersByKey.set(key, list);
  });

  // Assign parallel corridor lane offsets to distinct buses sharing the same X corridor bucket.
  const busKeys = Array.from(membersByKey.keys()).sort();
  const corridorBucketCount = new Map<string, number>();
  const trunkXByBus = new Map<string, number>();
  const wrapYByBus = new Map<string, number | null>();

  for (const key of busKeys) {
    const members = membersByKey.get(key)!;
    let minSrcX = Infinity;
    let maxSrcX = -Infinity;
    let minDstX = Infinity;
    let minY = Infinity;
    let maxY = -Infinity;
    let sumMidX = 0;
    let count = 0;

    for (const m of members) {
      const a = anchors.get(m.id);
      if (!a) continue;
      minSrcX = Math.min(minSrcX, a.source.x);
      maxSrcX = Math.max(maxSrcX, a.source.x);
      minDstX = Math.min(minDstX, a.target.x);
      minY = Math.min(minY, a.source.y, a.target.y);
      maxY = Math.max(maxY, a.source.y, a.target.y);
      sumMidX += (a.source.x + a.target.x) / 2;
      count += 1;
    }

    if (count === 0) {
      trunkXByBus.set(key, 0);
      wrapYByBus.set(key, null);
      continue;
    }

    const avgMidX = sumMidX / count;
    const isBackward = minDstX <= maxSrcX + 90;
    const bucket = `${Math.round(avgMidX / 120)}:${isBackward ? 'b' : 'f'}`;
    const laneIdx = corridorBucketCount.get(bucket) ?? 0;
    corridorBucketCount.set(bucket, laneIdx + 1);

    const laneShift = (laneIdx % 2 === 0 ? 1 : -1) * Math.ceil(laneIdx / 2) * laneSpacing;
    if (isBackward) {
      trunkXByBus.set(key, Math.round(maxSrcX + stubMin + laneIdx * laneSpacing));
      wrapYByBus.set(key, Math.round(minY - 54 - laneIdx * laneSpacing));
    } else {
      const minAllowed = maxSrcX + stubMin;
      const maxAllowed = minDstX - stubMin;
      const ideal = maxAllowed > minAllowed ? (minAllowed + maxAllowed) / 2 : avgMidX;
      trunkXByBus.set(key, Math.round(ideal + laneShift));
      wrapYByBus.set(key, null);
    }
    void minSrcX;
    void maxY;
  }

  // Build wire tag requests for every edge (both source and target sides).
  const tagRequests: WireTagRequest[] = [];
  for (const edge of edges) {
    const a = anchors.get(edge.id);
    if (!a) continue;
    const label = wireLabels.get(edge.id)!;
    const key = keyByEdge.get(edge.id)!;
    const trunkX = trunkXByBus.get(key) ?? (a.source.x + a.target.x) / 2;

    tagRequests.push({
      edgeId: edge.id,
      side: 'source',
      nodeId: edge.sourceDeviceId,
      label,
      anchorX: a.source.x,
      anchorY: a.source.y,
      stubLimitX: trunkX,
    });
    tagRequests.push({
      edgeId: edge.id,
      side: 'target',
      nodeId: edge.targetDeviceId,
      label,
      anchorX: a.target.x,
      anchorY: a.target.y,
      stubLimitX: trunkX,
    });
  }

  const resolvedTags = resolveWireTagPositions(tagRequests, nodeRects);
  const results = new Map<string, RoutedWireResult>();

  // Build SVG paths and designate a single trunk owner per multi-member bus.
  for (const [key, members] of membersByKey.entries()) {
    const validMembers = members.filter((m) => anchors.has(m.id));
    if (validMembers.length === 0) continue;

    const isBusMember = options.busEnabled && validMembers.length >= 2;
    const trunkX = trunkXByBus.get(key) ?? 0;
    const wrapY = wrapYByBus.get(key) ?? null;

    let trunkMinY = Infinity;
    let trunkMaxY = -Infinity;
    for (const m of validMembers) {
      const a = anchors.get(m.id)!;
      trunkMinY = Math.min(trunkMinY, a.source.y, a.target.y);
      trunkMaxY = Math.max(trunkMaxY, a.source.y, a.target.y);
    }

    const trunkPath = isBusMember
      ? wrapY !== null
        ? buildOrthogonalPathWithChamfer(
            [
              { x: trunkX, y: trunkMaxY },
              { x: trunkX, y: wrapY },
            ],
            chamfer,
          )
        : `M ${trunkX} ${trunkMinY} L ${trunkX} ${trunkMaxY}`
      : '';

    const trunkCenter: Point2D | undefined = isBusMember
      ? {
          x: trunkX,
          y: wrapY !== null ? wrapY : Math.round((trunkMinY + trunkMaxY) / 2),
        }
      : undefined;

    validMembers.forEach((edge, idx) => {
      const a = anchors.get(edge.id)!;
      const wireLabel = wireLabels.get(edge.id)!;
      const sourceTag = resolvedTags.get(`${edge.id}|source`)!;
      const targetTag = resolvedTags.get(`${edge.id}|target`)!;

      let points: Point2D[];
      let entryPath: string;
      let exitPath: string;
      const sourceStubEnd: Point2D = { x: trunkX, y: a.source.y };
      let targetStubStart: Point2D = { x: trunkX, y: a.target.y };

      if (wrapY !== null) {
        const dstStubX = Math.round(a.target.x - stubMin);
        targetStubStart = { x: dstStubX, y: a.target.y };
        points = [
          a.source,
          { x: trunkX, y: a.source.y },
          { x: trunkX, y: wrapY },
          { x: dstStubX, y: wrapY },
          { x: dstStubX, y: a.target.y },
          a.target,
        ];
        entryPath = buildOrthogonalPathWithChamfer([a.source, { x: trunkX, y: a.source.y }], chamfer);
        exitPath = buildOrthogonalPathWithChamfer(
          [
            { x: trunkX, y: wrapY },
            { x: dstStubX, y: wrapY },
            { x: dstStubX, y: a.target.y },
            a.target,
          ],
          chamfer,
        );
      } else {
        points = [
          a.source,
          { x: trunkX, y: a.source.y },
          { x: trunkX, y: a.target.y },
          a.target,
        ];
        entryPath = buildOrthogonalPathWithChamfer(
          [
            a.source,
            { x: trunkX, y: a.source.y },
            { x: trunkX, y: a.source.y + (a.target.y >= a.source.y ? chamfer : -chamfer) },
          ],
          chamfer,
        );
        exitPath = buildOrthogonalPathWithChamfer(
          [
            { x: trunkX, y: a.target.y + (a.source.y >= a.target.y ? chamfer : -chamfer) },
            { x: trunkX, y: a.target.y },
            a.target,
          ],
          chamfer,
        );
      }

      const fullPath = buildOrthogonalPathWithChamfer(points, chamfer);
      results.set(edge.id, {
        edgeId: edge.id,
        wireLabel,
        busKey: key,
        isBusMember,
        isTrunkOwner: isBusMember && idx === 0,
        busMemberCount: validMembers.length,
        fullPath,
        entryPath,
        trunkPath: isBusMember && idx === 0 ? trunkPath : '',
        exitPath,
        trunkCenter,
        sourceStubEnd,
        targetStubStart,
        sourceTag,
        targetTag,
      });
    });
  }

  return results;
}

export interface BusEdgeLayoutMeta {
  wireLabel: string;
  busKey: string;
  isBusMember: boolean;
  isTrunkOwner: boolean;
  busMemberCount: number;
  laneIndex: number;
  trunkX?: number;
  sourceTagLane: number;
  targetTagLane: number;
  srcNodeRect?: NodeRect;
  dstNodeRect?: NodeRect;
}

export interface OrthogonalWirePathParams {
  trunkX?: number;
  laneIndex?: number;
  srcNodeRect?: NodeRect;
  dstNodeRect?: NodeRect;
  chamferSize?: number;
}

export interface OrthogonalWirePathResult {
  path: string;
  trunkX: number;
  isPerimeter: boolean;
  trunkCenter: Point2D;
  sourceStubX: number;
  targetStubX: number;
}

/**
 * Computes a pixel-exact, strictly orthogonal, loop-free SVG path directly from
 * React Flow's live DOM-measured handle coordinates (sourceX, sourceY, targetX, targetY).
 */
export function buildOrthogonalWirePath(
  sourceX: number,
  sourceY: number,
  targetX: number,
  targetY: number,
  params: OrthogonalWirePathParams = {},
): OrthogonalWirePathResult {
  const chamfer = params.chamferSize ?? 5;
  const laneIndex = params.laneIndex ?? 0;

  // Straight horizontal link when handles align vertically and flow forward.
  if (targetX >= sourceX + 24 && Math.abs(targetY - sourceY) < 1.5) {
    const midX = Math.round((sourceX + targetX) / 2);
    return {
      path: `M ${sourceX} ${sourceY} L ${targetX} ${targetY}`,
      trunkX: midX,
      isPerimeter: false,
      trunkCenter: { x: midX, y: Math.round(sourceY) },
      sourceStubX: sourceX + 12,
      targetStubX: targetX - 12,
    };
  }

  // Forward L->R route: clamp trunkX strictly inside [sourceX + 18, targetX - 18] to guarantee zero loops.
  if (targetX >= sourceX + 36) {
    const minX = sourceX + 18;
    const maxX = targetX - 18;
    const idealX = params.trunkX !== undefined ? params.trunkX : (sourceX + targetX) / 2;
    const tx = Math.round(Math.max(minX, Math.min(maxX, idealX)));
    const safeChamfer = Math.min(
      chamfer,
      Math.abs(tx - sourceX) / 3,
      Math.abs(targetX - tx) / 3,
      Math.abs(targetY - sourceY) / 3,
    );
    const points: Point2D[] = [
      { x: sourceX, y: sourceY },
      { x: tx, y: sourceY },
      { x: tx, y: targetY },
      { x: targetX, y: targetY },
    ];
    return {
      path: buildOrthogonalPathWithChamfer(points, safeChamfer),
      trunkX: tx,
      isPerimeter: false,
      trunkCenter: { x: tx, y: Math.round((sourceY + targetY) / 2) },
      sourceStubX: tx,
      targetStubX: tx,
    };
  }

  // Very narrow forward gap (24..36px) — simple centered dogleg.
  if (targetX >= sourceX + 12 && Math.abs(targetY - sourceY) < 60) {
    const tx = Math.round((sourceX + targetX) / 2);
    return {
      path: buildOrthogonalPathWithChamfer(
        [
          { x: sourceX, y: sourceY },
          { x: tx, y: sourceY },
          { x: tx, y: targetY },
          { x: targetX, y: targetY },
        ],
        Math.min(3, Math.abs(targetX - sourceX) / 4, Math.abs(targetY - sourceY) / 4),
      ),
      trunkX: tx,
      isPerimeter: false,
      trunkCenter: { x: tx, y: Math.round((sourceY + targetY) / 2) },
      sourceStubX: tx,
      targetStubX: tx,
    };
  }

  // Close/backward route: travel strictly outside both node bounding boxes.
  const srcTop = params.srcNodeRect ? params.srcNodeRect.y : Math.min(sourceY, targetY) - 48;
  const srcBottom = params.srcNodeRect
    ? params.srcNodeRect.y + params.srcNodeRect.height
    : Math.max(sourceY, targetY) + 48;
  const dstTop = params.dstNodeRect ? params.dstNodeRect.y : Math.min(sourceY, targetY) - 48;
  const dstBottom = params.dstNodeRect
    ? params.dstNodeRect.y + params.dstNodeRect.height
    : Math.max(sourceY, targetY) + 48;

  const avgY = (sourceY + targetY) / 2;
  const topY = Math.min(srcTop, dstTop) - 28 - laneIndex * 14;
  const bottomY = Math.max(srcBottom, dstBottom) + 28 + laneIndex * 14;
  const corridorY = Math.round(
    Math.abs(avgY - topY) <= Math.abs(bottomY - avgY) ? topY : bottomY,
  );

  const outX = Math.round(sourceX + 26 + laneIndex * 12);
  const inX = Math.round(targetX - 26 - laneIndex * 12);

  const points: Point2D[] = [
    { x: sourceX, y: sourceY },
    { x: outX, y: sourceY },
    { x: outX, y: corridorY },
    { x: inX, y: corridorY },
    { x: inX, y: targetY },
    { x: targetX, y: targetY },
  ];

  return {
    path: buildOrthogonalPathWithChamfer(points, 4),
    trunkX: outX,
    isPerimeter: true,
    trunkCenter: { x: Math.round((outX + inX) / 2), y: corridorY },
    sourceStubX: outX,
    targetStubX: inX,
  };
}

/**
 * Computes bus grouping metadata, shared trunkX coordinates, and staggered wire-tag lane indices
 * without guessing handle Y positions (actual handle coordinates come live from React Flow).
 */
export function computeBusLayoutMeta(
  edges: TopologyEdge[],
  nodeRects: Map<string, NodeRect>,
  options: BusRoutingOptions = { busEnabled: true },
): Map<string, BusEdgeLayoutMeta> {
  const laneSpacing = options.laneSpacing ?? 16;
  const wireLabels = new Map<string, string>();
  const keyByEdge = new Map<string, string>();
  const membersByKey = new Map<string, TopologyEdge[]>();

  edges.forEach((edge, idx) => {
    wireLabels.set(edge.id, resolveWireLabel(edge, idx));
    const key = options.busEnabled ? computeBusKey(edge, nodeRects) : `single:${edge.id}`;
    keyByEdge.set(edge.id, key);
    const list = membersByKey.get(key) ?? [];
    list.push(edge);
    membersByKey.set(key, list);
  });

  // Assign staggered tag lanes (0, 1, 2) per node+side sorted by port index/id.
  const sourceTagLane = new Map<string, number>();
  const targetTagLane = new Map<string, number>();
  const bySource = new Map<string, TopologyEdge[]>();
  const byTarget = new Map<string, TopologyEdge[]>();
  for (const edge of edges) {
    const sl = bySource.get(edge.sourceDeviceId) ?? [];
    sl.push(edge);
    bySource.set(edge.sourceDeviceId, sl);
    const tl = byTarget.get(edge.targetDeviceId) ?? [];
    tl.push(edge);
    byTarget.set(edge.targetDeviceId, tl);
  }
  for (const list of bySource.values()) {
    list.sort((a, b) => (a.sourcePortIndex ?? 0) - (b.sourcePortIndex ?? 0) || a.id.localeCompare(b.id));
    list.forEach((e, i) => sourceTagLane.set(e.id, i % 2));
  }
  for (const list of byTarget.values()) {
    list.sort((a, b) => (a.targetPortIndex ?? 0) - (b.targetPortIndex ?? 0) || a.id.localeCompare(b.id));
    list.forEach((e, i) => targetTagLane.set(e.id, i % 2));
  }

  const busKeys = Array.from(membersByKey.keys()).sort();
  const corridorCount = new Map<string, number>();
  const result = new Map<string, BusEdgeLayoutMeta>();

  for (const key of busKeys) {
    const members = membersByKey.get(key)!;
    const isBusMember = options.busEnabled && members.length >= 2;

    let maxSrcRight = -Infinity;
    let minDstLeft = Infinity;
    let sumMidX = 0;
    let validCount = 0;

    for (const m of members) {
      const s = nodeRects.get(m.sourceDeviceId);
      const d = nodeRects.get(m.targetDeviceId);
      if (!s || !d) continue;
      maxSrcRight = Math.max(maxSrcRight, s.x + s.width);
      minDstLeft = Math.min(minDstLeft, d.x);
      sumMidX += (s.x + s.width + d.x) / 2;
      validCount += 1;
    }

    const bucket = validCount > 0 ? String(Math.round(sumMidX / validCount / 160)) : '0';
    const laneIndex = corridorCount.get(bucket) ?? 0;
    corridorCount.set(bucket, laneIndex + 1);

    let trunkX: number | undefined;
    if (validCount > 0 && minDstLeft >= maxSrcRight + 40) {
      const shift = (laneIndex % 2 === 0 ? 1 : -1) * Math.ceil(laneIndex / 2) * laneSpacing;
      const base = (maxSrcRight + minDstLeft) / 2;
      trunkX = Math.round(Math.max(maxSrcRight + 22, Math.min(minDstLeft - 22, base + shift)));
    }

    members.forEach((edge, idx) => {
      result.set(edge.id, {
        wireLabel: wireLabels.get(edge.id)!,
        busKey: key,
        isBusMember,
        isTrunkOwner: isBusMember && idx === 0,
        busMemberCount: members.length,
        laneIndex,
        trunkX,
        sourceTagLane: sourceTagLane.get(edge.id) ?? 0,
        targetTagLane: targetTagLane.get(edge.id) ?? 0,
        srcNodeRect: nodeRects.get(edge.sourceDeviceId),
        dstNodeRect: nodeRects.get(edge.targetDeviceId),
      });
    });
  }

  return result;
}
