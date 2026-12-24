import { describe, expect, it } from 'vitest';
import type { TopologyEdge } from '../types/broadcast';
import {
  buildOrthogonalWirePath,
  computeBusLayoutMeta,
  computeBusRouting,
  resolveWireLabel,
  resolveWireTagPositions,
  type EdgeAnchorPair,
  type NodeRect,
  type WireTagRect,
} from './busRouting';

function boxesOverlap(a: WireTagRect, b: WireTagRect): boolean {
  return (
    Math.abs(a.x - b.x) < (a.width + b.width) / 2 &&
    Math.abs(a.y - b.y) < (a.height + b.height) / 2
  );
}

describe('busRouting utilities', () => {
  it('resolves explicit wire labels or deterministic coded fallbacks', () => {
    expect(
      resolveWireLabel(
        { id: 'e1', sourceDeviceId: 'a', targetDeviceId: 'b', signalType: 'Sdi', wireLabel: '0104-HD' },
        0,
      ),
    ).toBe('0104-HD');
    expect(
      resolveWireLabel(
        { id: 'e2', sourceDeviceId: 'a', targetDeviceId: 'b', signalType: 'AudioDante' },
        0,
      ),
    ).toBe('01-DNT');
    expect(
      resolveWireLabel(
        { id: 'e3', sourceDeviceId: 'a', targetDeviceId: 'b', signalType: 'AudioAnalog' },
        2,
      ),
    ).toBe('03-AA');
  });

  it('groups parallel cables into a shared orthogonal bus trunk with no curved SVG commands', () => {
    const nodes = new Map<string, NodeRect>([
      ['src', { id: 'src', x: 50, y: 80, width: 280, height: 260 }],
      ['dst', { id: 'dst', x: 640, y: 80, width: 280, height: 260 }],
    ]);

    const edges: TopologyEdge[] = [
      { id: 'e1', sourceDeviceId: 'src', targetDeviceId: 'dst', signalType: 'Sdi', wireLabel: '01-HD' },
      { id: 'e2', sourceDeviceId: 'src', targetDeviceId: 'dst', signalType: 'Sdi', wireLabel: '02-HD' },
      { id: 'e3', sourceDeviceId: 'src', targetDeviceId: 'dst', signalType: 'Sdi', wireLabel: '03-HD' },
      { id: 'e4', sourceDeviceId: 'src', targetDeviceId: 'dst', signalType: 'AudioDante', wireLabel: '01-DNT' },
      { id: 'e5', sourceDeviceId: 'src', targetDeviceId: 'dst', signalType: 'AudioDante', wireLabel: '02-DNT' },
    ];

    const anchors = new Map<string, EdgeAnchorPair>([
      ['e1', { source: { x: 330, y: 120 }, target: { x: 640, y: 120 } }],
      ['e2', { source: { x: 330, y: 142 }, target: { x: 640, y: 142 } }],
      ['e3', { source: { x: 330, y: 164 }, target: { x: 640, y: 164 } }],
      ['e4', { source: { x: 330, y: 210 }, target: { x: 640, y: 210 } }],
      ['e5', { source: { x: 330, y: 232 }, target: { x: 640, y: 232 } }],
    ]);

    const routed = computeBusRouting(edges, nodes, anchors, { busEnabled: true });

    expect(routed.size).toBe(5);
    const sdiOwners = ['e1', 'e2', 'e3'].filter((id) => routed.get(id)?.isTrunkOwner);
    expect(sdiOwners).toHaveLength(1);
    const danteOwners = ['e4', 'e5'].filter((id) => routed.get(id)?.isTrunkOwner);
    expect(danteOwners).toHaveLength(1);

    // Distinct bus trunks use separate X coordinates.
    const sdiTrunkX = routed.get('e1')!.sourceStubEnd.x;
    const danteTrunkX = routed.get('e4')!.sourceStubEnd.x;
    expect(sdiTrunkX).not.toBe(danteTrunkX);

    // Every path uses only M/L (orthogonal + chamfer), never C/Q curves.
    for (const r of routed.values()) {
      expect(r.fullPath).not.toMatch(/[CQSAcqsa]/);
      expect(r.sourceTag.label.length).toBeGreaterThan(0);
      expect(r.targetTag.label.length).toBeGreaterThan(0);
    }
  });

  it('places 12 dense stacked wire tags and identical-Y tags without overlap', () => {
    const nodes = new Map<string, NodeRect>([
      ['mtx', { id: 'mtx', x: 100, y: 50, width: 300, height: 400 }],
    ]);

    const requests = Array.from({ length: 12 }, (_, idx) => ({
      edgeId: `e-${idx}`,
      side: 'source' as const,
      nodeId: 'mtx',
      label: `0${idx + 1}-HD-SDI`,
      anchorX: 400,
      anchorY: idx < 3 ? 120 : 120 + (idx - 2) * 8,
      stubLimitX: 640,
    }));

    const placed = Array.from(resolveWireTagPositions(requests, nodes).values());
    expect(placed).toHaveLength(12);

    for (let i = 0; i < placed.length; i++) {
      for (let j = i + 1; j < placed.length; j++) {
        expect(boxesOverlap(placed[i], placed[j])).toBe(false);
      }
      // Every tag stays strictly outside the right border of the source node.
      expect(placed[i].x - placed[i].width / 2).toBeGreaterThanOrEqual(400 + 10);
    }
  });

  it('builds exact, loop-free orthogonal paths anchored to live handle coordinates', () => {
    // Straight horizontal line.
    const straight = buildOrthogonalWirePath(100, 200, 400, 200);
    expect(straight.path).toBe('M 100 200 L 400 200');
    expect(straight.isPerimeter).toBe(false);

    // Forward L->R clamps trunkX strictly between sourceX and targetX (no loop).
    const fwd = buildOrthogonalWirePath(100, 120, 400, 280, { trunkX: 999 });
    expect(fwd.path.startsWith('M 100 120 ')).toBe(true);
    expect(fwd.path.endsWith('L 400 280')).toBe(true);
    expect(fwd.trunkX).toBeGreaterThan(100);
    expect(fwd.trunkX).toBeLessThan(400);
    expect(fwd.isPerimeter).toBe(false);
    expect(fwd.path).not.toMatch(/[CQSAcqsa]/);

    // Backward route clears outside both node boxes.
    const back = buildOrthogonalWirePath(500, 160, 120, 200, {
      srcNodeRect: { id: 'b', x: 300, y: 100, width: 200, height: 180 },
      dstNodeRect: { id: 'a', x: 120, y: 100, width: 200, height: 180 },
      laneIndex: 0,
    });
    expect(back.isPerimeter).toBe(true);
    expect(back.trunkCenter.y).toBeLessThan(100);
    expect(back.path.startsWith('M 500 160 ')).toBe(true);
    expect(back.path.endsWith('L 120 200')).toBe(true);

    // computeBusLayoutMeta assigns one trunk owner per multi-member bus.
    const rects = new Map<string, NodeRect>([
      ['s', { id: 's', x: 0, y: 0, width: 200, height: 200 }],
      ['d', { id: 'd', x: 500, y: 0, width: 200, height: 200 }],
    ]);
    const meta = computeBusLayoutMeta(
      [
        { id: 'e1', sourceDeviceId: 's', targetDeviceId: 'd', signalType: 'Sdi', sourcePortIndex: 0, targetPortIndex: 0 },
        { id: 'e2', sourceDeviceId: 's', targetDeviceId: 'd', signalType: 'Sdi', sourcePortIndex: 1, targetPortIndex: 1 },
      ],
      rects,
      { busEnabled: true },
    );
    expect(meta.get('e1')?.isBusMember).toBe(true);
    expect(meta.get('e1')?.isTrunkOwner).toBe(true);
    expect(meta.get('e2')?.isTrunkOwner).toBe(false);
    expect(meta.get('e1')?.trunkX).toBe(meta.get('e2')?.trunkX);
  });
});
