import { BaseEdge, EdgeLabelRenderer, type EdgeProps } from '@xyflow/react';
import { buildOrthogonalWirePath, estimateTagWidth } from '../../utils/busRouting';
import type { BroadcastFlowEdge } from './types';

export function BroadcastWireEdge({
  id,
  sourceX,
  sourceY,
  targetX,
  targetY,
  data,
  markerEnd,
  selected,
}: EdgeProps<BroadcastFlowEdge>) {
  const stroke = data?.stroke ?? '#94a3b8';
  const baseWidth = data?.strokeWidth ?? 2;
  const strokeWidth = selected ? baseWidth + 1.1 : baseWidth;
  const opacity = data?.isDimmed ? 0.18 : 1;
  const dash = data?.isTraced ? undefined : data?.strokeDasharray;
  const busMeta = data?.busMeta ?? null;

  // Always compute path directly from React Flow's real DOM-measured handle coordinates
  // so the wire starts and ends at the exact center of the handle circles.
  const routed = buildOrthogonalWirePath(sourceX, sourceY, targetX, targetY, {
    trunkX: busMeta?.trunkX,
    laneIndex: busMeta?.laneIndex ?? 0,
    srcNodeRect: busMeta?.srcNodeRect,
    dstNodeRect: busMeta?.dstNodeRect,
    chamferSize: 5,
  });

  const isMacro = Boolean(data?.isMacroEdge);
  const wireLabel = data?.wireLabel || busMeta?.wireLabel || '';
  const macroLabel = data?.aggregatedSummary || data?.label || null;
  const tagHalfW = estimateTagWidth(wireLabel) / 2;

  const spanX = targetX - sourceX;
  const showDualTags = !isMacro && Boolean(wireLabel) && (!routed.isPerimeter ? spanX >= 90 : true);
  const srcTagX = Math.round(sourceX + 12 + (busMeta?.sourceTagLane ?? 0) * 66 + tagHalfW);
  const dstTagX = Math.round(targetX - 12 - (busMeta?.targetTagLane ?? 0) * 66 - tagHalfW);

  const effectiveSrcTagX =
    !routed.isPerimeter && spanX < tagHalfW * 4 + 40
      ? Math.round(sourceX + Math.min(spanX * 0.28, 12 + tagHalfW))
      : srcTagX;
  const effectiveDstTagX =
    !routed.isPerimeter && spanX < tagHalfW * 4 + 40
      ? Math.round(targetX - Math.min(spanX * 0.28, 12 + tagHalfW))
      : dstTagX;

  return (
    <g className="bc-wire-edge" style={{ opacity }}>
      <BaseEdge
        id={id}
        path={routed.path}
        markerEnd={markerEnd}
        style={{
          stroke,
          strokeWidth: isMacro
            ? Math.max(strokeWidth, 3)
            : busMeta?.isBusMember
              ? Math.max(strokeWidth, 2.2)
              : strokeWidth,
          strokeDasharray: dash,
        }}
      />

      {busMeta?.isBusMember && !routed.isPerimeter && (
        <>
          <circle cx={routed.trunkX} cy={sourceY} r={2.6} fill={stroke} />
          <circle cx={routed.trunkX} cy={targetY} r={2.6} fill={stroke} />
        </>
      )}

      <EdgeLabelRenderer>
        {isMacro && macroLabel ? (
          <div
            className="bc-macro-edge-label nodrag nopan mono"
            style={{
              transform: `translate(-50%, -50%) translate(${routed.trunkCenter.x}px, ${routed.trunkCenter.y}px)`,
              borderColor: stroke,
              color: '#f8fafc',
            }}
          >
            {macroLabel}
          </div>
        ) : (
          <>
            {showDualTags && (
              <>
                <div
                  className="bc-wire-tag nodrag nopan mono"
                  style={{
                    transform: `translate(-50%, -50%) translate(${effectiveSrcTagX}px, ${sourceY}px)`,
                    borderColor: stroke,
                    opacity,
                  }}
                  title={`Cable origen: ${wireLabel}`}
                >
                  {wireLabel}
                </div>
                <div
                  className="bc-wire-tag nodrag nopan mono"
                  style={{
                    transform: `translate(-50%, -50%) translate(${effectiveDstTagX}px, ${targetY}px)`,
                    borderColor: stroke,
                    opacity,
                  }}
                  title={`Cable destino: ${wireLabel}`}
                >
                  {wireLabel}
                </div>
              </>
            )}
            {busMeta?.isTrunkOwner && (
              <div
                className="bc-bus-badge nodrag nopan mono"
                style={{
                  transform: `translate(-50%, -50%) translate(${routed.trunkCenter.x}px, ${routed.trunkCenter.y}px)`,
                  borderColor: stroke,
                  color: stroke,
                  opacity,
                }}
              >
                BUS ×{busMeta.busMemberCount}
              </div>
            )}
          </>
        )}
      </EdgeLabelRenderer>
    </g>
  );
}
