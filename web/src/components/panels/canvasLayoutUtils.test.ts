import { describe, expect, it } from 'vitest';
import type { CustomWidgetDefinition } from '../../types/broadcast';
import {
  applyCanvasAlignment,
  computeSnapGuides,
  duplicateWidgets,
} from './canvasLayoutUtils';

function makeWidget(id: string, x: number, y: number, width = 200, height = 120): CustomWidgetDefinition {
  return {
    id,
    type: 'KpiGauge',
    title: id,
    binding: {},
    colSpan: 4,
    rowSpan: 1,
    x,
    y,
    width,
    height,
  };
}

describe('canvasLayoutUtils', () => {
  it('computes smart snap guides when widget edges align within threshold', () => {
    const target = makeWidget('w1', 100, 50, 200, 120);
    const guides = computeSnapGuides({ id: 'w2', x: 103, y: 54, width: 200, height: 120 }, [target]);
    expect(guides.snappedX).toBe(100);
    expect(guides.snappedY).toBe(50);
    expect(guides.vertical).toContain(100);
    expect(guides.horizontal).toContain(50);
  });

  it('aligns and distributes selected widgets in Canvas mode', () => {
    const w1 = makeWidget('w1', 16, 16, 100, 100);
    const w2 = makeWidget('w2', 180, 48, 120, 80);
    const w3 = makeWidget('w3', 400, 96, 100, 140);

    const leftAligned = applyCanvasAlignment([w1, w2, w3], ['w1', 'w2'], 'left');
    expect(leftAligned.find((w) => w.id === 'w2')?.x).toBe(16);

    const matchedW = applyCanvasAlignment([w1, w2, w3], ['w1', 'w2'], 'matchWidth');
    expect(matchedW.find((w) => w.id === 'w2')?.width).toBe(100);

    const distributed = applyCanvasAlignment([w1, w2, w3], ['w1', 'w2', 'w3'], 'distributeH');
    // total span = 500 - 16 = 484; widths = 320; gap = 82; w2.x = 16 + 100 + 82 = 198
    expect(distributed.find((w) => w.id === 'w2')?.x).toBe(198);
  });

  it('duplicates selected widgets with +16px offset and new ids', () => {
    const w1 = makeWidget('w1', 32, 48);
    const { nextWidgets, createdIds } = duplicateWidgets([w1], ['w1']);
    expect(nextWidgets).toHaveLength(2);
    expect(createdIds).toHaveLength(1);
    expect(nextWidgets[1].x).toBe(48);
    expect(nextWidgets[1].y).toBe(64);
    expect(nextWidgets[1].title).toBe('w1 (copia)');
  });
});
