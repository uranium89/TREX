import { useEffect, useRef, useState } from 'react';
import type { ReactNode } from 'react';

import { Button } from 'antd';

interface GraphTransform {
  x: number;
  y: number;
  k: number;
}

interface MinimapDot {
  cx: number;
  cy: number;
}

interface GraphCanvasProps {
  width: number;
  height: number;
  ariaLabel: string;
  minimapDots: MinimapDot[];
  children: ReactNode;
}

const MIN_ZOOM = 0.3;
const MAX_ZOOM = 3.5;

function clampZoom(k: number): number {
  return Math.min(MAX_ZOOM, Math.max(MIN_ZOOM, k));
}

/**
 * Dependency-free interactive SVG canvas, porting `graph-canvas.js`:
 * wheel zoom (clamped 0.3–3.5), pointer-drag panning (node clicks are not
 * pans), Zoom in/out/Fit controls, and a minimap viewport indicator.
 * All node/edge content is rendered by the caller as React text/SVG only.
 */
export default function GraphCanvas({
  width,
  height,
  ariaLabel,
  minimapDots,
  children
}: GraphCanvasProps) {
  const svgRef = useRef<SVGSVGElement | null>(null);
  const dragRef = useRef<{ startX: number; startY: number } | null>(null);
  const [view, setView] = useState<GraphTransform>({ x: 0, y: 0, k: 1 });

  useEffect(() => {
    const svg = svgRef.current;
    if (svg === null) {
      return undefined;
    }

    function onWheel(event: WheelEvent): void {
      event.preventDefault();
      const factor = event.deltaY < 0 ? 1.12 : 0.89;
      setView((current) => ({ ...current, k: clampZoom(current.k * factor) }));
    }

    svg.addEventListener('wheel', onWheel, { passive: false });
    return () => svg.removeEventListener('wheel', onWheel);
  }, []);

  function handlePointerDown(event: React.PointerEvent<SVGSVGElement>): void {
    if ((event.target as Element).closest('.graph-node') !== null) {
      return;
    }

    dragRef.current = {
      startX: event.clientX - view.x,
      startY: event.clientY - view.y
    };
    event.currentTarget.setPointerCapture(event.pointerId);
  }

  function handlePointerMove(event: React.PointerEvent<SVGSVGElement>): void {
    if (dragRef.current === null) {
      return;
    }

    setView((current) => ({
      ...current,
      x: event.clientX - dragRef.current!.startX,
      y: event.clientY - dragRef.current!.startY
    }));
  }

  function endDrag(): void {
    dragRef.current = null;
  }

  const viewBox = `-40 -40 ${width} ${height}`;

  return (
    <div className="graph-shell">
      <svg
        ref={svgRef}
        className="graph-canvas"
        viewBox={viewBox}
        data-graph-canvas=""
        data-base-width={width}
        data-base-height={height}
        role="img"
        aria-label={ariaLabel}
        onPointerDown={handlePointerDown}
        onPointerMove={handlePointerMove}
        onPointerUp={endDrag}
        onPointerCancel={endDrag}
      >
        <g
          data-graph-transform=""
          transform={`translate(${view.x},${view.y}) scale(${view.k})`}
        >
          {children}
        </g>
      </svg>
      <div className="graph-controls">
        <Button
          size="small"
          aria-label="Zoom in"
          onClick={() => setView((current) => ({ ...current, k: clampZoom(current.k * 1.25) }))}
        >
          +
        </Button>
        <Button
          size="small"
          aria-label="Zoom out"
          onClick={() => setView((current) => ({ ...current, k: clampZoom(current.k * 0.8) }))}
        >
          −
        </Button>
        <Button size="small" onClick={() => setView({ x: 0, y: 0, k: 1 })}>
          Fit
        </Button>
      </div>
      <svg className="graph-minimap" viewBox={viewBox} aria-hidden="true">
        {minimapDots.map((dot, index) => (
          <circle
            key={index}
            cx={dot.cx}
            cy={dot.cy}
            r={7}
            className="minimap-dot"
          />
        ))}
        <rect
          className="graph-viewport"
          x={-view.x / view.k}
          y={-view.y / view.k}
          width={width / view.k}
          height={height / view.k}
        />
      </svg>
    </div>
  );
}
