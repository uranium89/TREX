import type { GraphNode, GraphNodeEdge } from '../api/types';

export interface GraphPosition {
  x: number;
  y: number;
}

/**
 * Deterministic DAG layout, ported from `GraphLayout.ComputeDag`:
 * depth is the longest parent path (capped at the node count so cycles
 * settle instead of growing forever); nodes are ordered by label per depth.
 */
export function computeDagLayout(
  nodes: GraphNode[],
  edges: GraphNodeEdge[],
  horizontalSpacing = 220,
  verticalSpacing = 120
): Map<string, GraphPosition> {
  const ids = new Set(nodes.map((node) => node.id));
  const parents = new Map<string, string[]>(
    nodes.map((node) => [node.id, []])
  );
  for (const edge of edges) {
    if (ids.has(edge.fromNodeId) && ids.has(edge.toNodeId)) {
      parents.get(edge.toNodeId)?.push(edge.fromNodeId);
    }
  }

  const depths = new Map<string, number>(nodes.map((node) => [node.id, 0]));
  for (let iteration = 0; iteration < nodes.length; iteration += 1) {
    let changed = false;
    for (const node of nodes) {
      for (const parent of parents.get(node.id) ?? []) {
        const candidate = Math.min(nodes.length, (depths.get(parent) ?? 0) + 1);
        if (candidate > (depths.get(node.id) ?? 0)) {
          depths.set(node.id, candidate);
          changed = true;
        }
      }
    }

    if (!changed) {
      break;
    }
  }

  const groups = new Map<number, GraphNode[]>();
  for (const node of nodes) {
    const depth = depths.get(node.id) ?? 0;
    const group = groups.get(depth) ?? [];
    group.push(node);
    groups.set(depth, group);
  }

  const positions = new Map<string, GraphPosition>();
  for (const depth of [...groups.keys()].sort((a, b) => a - b)) {
    const group = (groups.get(depth) ?? []).sort((a, b) =>
      a.label.localeCompare(b.label)
    );
    group.forEach((node, index) => {
      positions.set(node.id, {
        x: depth * horizontalSpacing,
        y: index * verticalSpacing
      });
    });
  }

  return positions;
}

/**
 * Fixed-seed force layout, ported from `GraphLayout.ComputeForce`:
 * nodes start on a circle and relax with a fixed iteration count, so the
 * same snapshot always renders the same coordinates.
 */
export function computeForceLayout(
  ids: string[],
  edges: { from: string; to: string }[],
  radius = 380,
  iterations = 140
): Map<string, GraphPosition> {
  const ordered = [...new Set(ids)].sort();
  if (ordered.length === 0) {
    return new Map();
  }

  const positions = new Map<string, GraphPosition>();
  ordered.forEach((id, index) => {
    const angle = (2 * Math.PI * index) / ordered.length;
    positions.set(id, {
      x: Math.cos(angle) * radius,
      y: Math.sin(angle) * radius
    });
  });

  const idSet = new Set(ordered);
  const links = edges.filter(
    (edge) => idSet.has(edge.from) && idSet.has(edge.to)
  );
  const k = Math.sqrt((radius * radius) / ordered.length);

  for (let iteration = 0; iteration < iterations; iteration += 1) {
    const forces = new Map<string, GraphPosition>(
      ordered.map((id) => [id, { x: 0, y: 0 }])
    );

    for (let i = 0; i < ordered.length; i += 1) {
      for (let j = i + 1; j < ordered.length; j += 1) {
        const aId = ordered[i] as string;
        const bId = ordered[j] as string;
        const a = positions.get(aId) as GraphPosition;
        const b = positions.get(bId) as GraphPosition;
        const dx = a.x - b.x;
        const dy = a.y - b.y;
        const distance = Math.max(0.1, Math.hypot(dx, dy));
        const repulsion = (k * k) / distance;
        const ux = dx / distance;
        const uy = dy / distance;
        const forceA = forces.get(aId) as GraphPosition;
        const forceB = forces.get(bId) as GraphPosition;
        forceA.x += ux * repulsion;
        forceA.y += uy * repulsion;
        forceB.x -= ux * repulsion;
        forceB.y -= uy * repulsion;
      }
    }

    for (const link of links) {
      const a = positions.get(link.from) as GraphPosition;
      const b = positions.get(link.to) as GraphPosition;
      const dx = a.x - b.x;
      const dy = a.y - b.y;
      const distance = Math.max(0.1, Math.hypot(dx, dy));
      const attraction = (distance * distance) / k;
      const ux = dx / distance;
      const uy = dy / distance;
      const forceFrom = forces.get(link.from) as GraphPosition;
      const forceTo = forces.get(link.to) as GraphPosition;
      forceFrom.x -= ux * attraction;
      forceFrom.y -= uy * attraction;
      forceTo.x += ux * attraction;
      forceTo.y += uy * attraction;
    }

    const temperature = 12;
    for (const id of ordered) {
      const position = positions.get(id) as GraphPosition;
      const force = forces.get(id) as GraphPosition;
      const magnitude = Math.max(0.1, Math.hypot(force.x, force.y));
      const step = Math.min(temperature, magnitude);
      positions.set(id, {
        x: position.x + (force.x / magnitude) * step,
        y: position.y + (force.y / magnitude) * step
      });
    }
  }

  return positions;
}
