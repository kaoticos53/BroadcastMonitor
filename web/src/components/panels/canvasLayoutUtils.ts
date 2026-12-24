import type { CustomWidgetDefinition } from '../../types/broadcast';

export const CANVAS_SNAP_PX = 16;

export function snapToGrid(val: number, step = CANVAS_SNAP_PX): number {
  return Math.max(0, Math.round(val / step) * step);
}

export interface SnapGuideLines {
  vertical: number[];
  horizontal: number[];
  snappedX: number;
  snappedY: number;
}

/**
 * Computes smart alignment guides against sibling widgets within `threshold` px,
 * snapping x/y to matching edges or falling back to the 16px grid.
 */
export function computeSnapGuides(
  moving: { id: string; x: number; y: number; width: number; height: number },
  others: CustomWidgetDefinition[],
  threshold = 6,
): SnapGuideLines {
  let snappedX = snapToGrid(moving.x);
  let snappedY = snapToGrid(moving.y);
  const vertical: number[] = [];
  const horizontal: number[] = [];

  for (const other of others) {
    if (other.id === moving.id) continue;
    const otherRight = other.x + other.width;
    const otherBottom = other.y + other.height;
    const movingRight = moving.x + moving.width;
    const movingBottom = moving.y + moving.height;

    if (Math.abs(moving.x - other.x) <= threshold) {
      snappedX = other.x;
      vertical.push(other.x);
    } else if (Math.abs(moving.x - otherRight) <= threshold) {
      snappedX = otherRight;
      vertical.push(otherRight);
    } else if (Math.abs(movingRight - otherRight) <= threshold) {
      snappedX = Math.max(0, otherRight - moving.width);
      vertical.push(otherRight);
    }

    if (Math.abs(moving.y - other.y) <= threshold) {
      snappedY = other.y;
      horizontal.push(other.y);
    } else if (Math.abs(moving.y - otherBottom) <= threshold) {
      snappedY = otherBottom;
      horizontal.push(otherBottom);
    } else if (Math.abs(movingBottom - otherBottom) <= threshold) {
      snappedY = Math.max(0, otherBottom - moving.height);
      horizontal.push(otherBottom);
    }
  }

  return {
    vertical: Array.from(new Set(vertical)),
    horizontal: Array.from(new Set(horizontal)),
    snappedX,
    snappedY,
  };
}

export type CanvasAlignAction =
  | 'left'
  | 'right'
  | 'top'
  | 'bottom'
  | 'matchWidth'
  | 'matchHeight'
  | 'distributeH'
  | 'distributeV';

export function applyCanvasAlignment(
  widgets: CustomWidgetDefinition[],
  selectedIds: string[],
  action: CanvasAlignAction,
): CustomWidgetDefinition[] {
  if (selectedIds.length < 2) return widgets;
  const selected = widgets.filter((w) => selectedIds.includes(w.id));
  if (selected.length < 2) return widgets;

  const anchor = widgets.find((w) => w.id === selectedIds[0]) ?? selected[0];
  const minX = Math.min(...selected.map((w) => w.x));
  const minY = Math.min(...selected.map((w) => w.y));
  const maxRight = Math.max(...selected.map((w) => w.x + w.width));
  const maxBottom = Math.max(...selected.map((w) => w.y + w.height));

  if (action === 'distributeH' && selected.length >= 3) {
    const sorted = [...selected].sort((a, b) => a.x - b.x);
    const totalWidths = sorted.reduce((acc, w) => acc + w.width, 0);
    const span = maxRight - minX;
    const gap = Math.max(0, (span - totalWidths) / (sorted.length - 1));
    let cursor = minX;
    const nextX = new Map<string, number>();
    for (const w of sorted) {
      nextX.set(w.id, Math.round(cursor));
      cursor += w.width + gap;
    }
    return widgets.map((w) => (nextX.has(w.id) ? { ...w, x: nextX.get(w.id)! } : w));
  }

  if (action === 'distributeV' && selected.length >= 3) {
    const sorted = [...selected].sort((a, b) => a.y - b.y);
    const totalHeights = sorted.reduce((acc, w) => acc + w.height, 0);
    const span = maxBottom - minY;
    const gap = Math.max(0, (span - totalHeights) / (sorted.length - 1));
    let cursor = minY;
    const nextY = new Map<string, number>();
    for (const w of sorted) {
      nextY.set(w.id, Math.round(cursor));
      cursor += w.height + gap;
    }
    return widgets.map((w) => (nextY.has(w.id) ? { ...w, y: nextY.get(w.id)! } : w));
  }

  return widgets.map((w) => {
    if (!selectedIds.includes(w.id)) return w;
    switch (action) {
      case 'left':
        return { ...w, x: minX };
      case 'right':
        return { ...w, x: Math.max(0, maxRight - w.width) };
      case 'top':
        return { ...w, y: minY };
      case 'bottom':
        return { ...w, y: Math.max(0, maxBottom - w.height) };
      case 'matchWidth':
        return { ...w, width: anchor.width };
      case 'matchHeight':
        return { ...w, height: anchor.height };
      default:
        return w;
    }
  });
}

export function duplicateWidgets(
  widgets: CustomWidgetDefinition[],
  selectedIds: string[],
): { nextWidgets: CustomWidgetDefinition[]; createdIds: string[] } {
  const targets = widgets.filter((w) => selectedIds.includes(w.id));
  if (targets.length === 0) return { nextWidgets: widgets, createdIds: [] };

  const stamp = Date.now().toString(36);
  const clones = targets.map((w, idx) => {
    const cloned: CustomWidgetDefinition = structuredClone(w);
    cloned.id = `w-${stamp}-dup-${idx}`;
    cloned.title = `${w.title} (copia)`;
    cloned.x = w.x + CANVAS_SNAP_PX;
    cloned.y = w.y + CANVAS_SNAP_PX;
    return cloned;
  });

  return {
    nextWidgets: [...widgets, ...clones],
    createdIds: clones.map((c) => c.id),
  };
}
