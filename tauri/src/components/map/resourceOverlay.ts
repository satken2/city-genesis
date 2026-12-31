/**
 * Underground resource areas for CityMapCanvas: a thin fill, a pattern per product, and a boundary line, as on the 3D map
 * (Unity's ResourceManager and ResourceMap.hlsl). Names are placed by mapLabels.ts.
 */

import { RESOURCE_NONMETALLIC, RESOURCE_OIL, RESOURCE_WATER } from "../../constants";
import { resourceColor } from "../display/resourceColors";

export type CityMapResourceArea = {
  productId: number;
  name: string | undefined;
  polygon: [number, number][];
  center_point: [number, number] | null;
};

const LINE_PX = 3;
const RIM_PX = 1.5;
const RIM_COLOR = "rgba(255, 255, 255, 0.8)";
const CORNER_PX = 16;
const FILL_ALPHA = 0.3;
const PATTERN_ALPHA = 0.5;
const TILE_SIZE = 64;
const TILE_MAX_PX = 48;

/** One seamless pattern tile. Y follows world +Z. */
function buildTile(productId: number): HTMLCanvasElement {
  const tile = document.createElement("canvas");
  tile.width = tile.height = TILE_SIZE;
  const ctx = tile.getContext("2d")!;
  const color = resourceColor(productId);
  ctx.fillStyle = color;
  ctx.strokeStyle = color;
  ctx.beginPath();

  if (productId === RESOURCE_NONMETALLIC) {
    const half = TILE_SIZE * 0.225;
    for (const [x, y] of [[0, 0], [1, 0], [0, 1], [1, 1], [0.5, 0.5]].map((p) => p.map((v) => v * TILE_SIZE))) {
      ctx.moveTo(x - half, y);
      ctx.lineTo(x, y - half);
      ctx.lineTo(x + half, y);
      ctx.lineTo(x, y + half);
      ctx.closePath();
    }
    ctx.fill();
    return tile;
  }

  if (productId === RESOURCE_WATER) {
    const height = (row: number, x: number) => TILE_SIZE * (row + 0.08 * Math.sin((x / TILE_SIZE) * Math.PI * 2));
    for (const row of [0.25, 0.75]) {
      ctx.moveTo(-4, height(row, -4));
      for (let x = -2; x <= TILE_SIZE + 4; x += 2) ctx.lineTo(x, height(row, x));
    }
    ctx.lineWidth = TILE_SIZE * 0.12;
    ctx.stroke();
    return tile;
  }

  // Lines run past the tile so that stripes stay whole where tiles meet.
  const crossed = productId === RESOURCE_OIL;
  for (const k of [0, 1, 2]) {
    ctx.moveTo((k + 1) * TILE_SIZE, -TILE_SIZE);
    ctx.lineTo((k - 2) * TILE_SIZE, TILE_SIZE * 2);
    if (crossed) {
      ctx.moveTo((k - 2) * TILE_SIZE, -TILE_SIZE);
      ctx.lineTo((k + 1) * TILE_SIZE, TILE_SIZE * 2);
    }
  }
  ctx.lineWidth = TILE_SIZE * (crossed ? 0.11 : 0.17);
  ctx.stroke();
  return tile;
}

const tiles = new Map<number, HTMLCanvasElement>();

function tileOf(productId: number): HTMLCanvasElement {
  let tile = tiles.get(productId);
  if (!tile) tiles.set(productId, tile = buildTile(productId));
  return tile;
}

/** Outline with an arc of the same radius at every corner, smaller only where an arc would pass the middle of an edge. */
function roundedOutline(polygon: [number, number][], radius: number): Path2D {
  const path = new Path2D();
  polygon.forEach(([x, z], i) => {
    const [ax, az] = polygon[(i + polygon.length - 1) % polygon.length];
    const [bx, bz] = polygon[(i + 1) % polygon.length];
    const before = Math.hypot(ax - x, az - z);
    const after = Math.hypot(bx - x, bz - z);
    const dot = (ax - x) * (bx - x) + (az - z) * (bz - z);
    const tanHalfAngle = Math.sqrt(Math.max(0, before * after - dot) / Math.max(1e-9, before * after + dot));
    if (i === 0) path.moveTo((ax + x) / 2, (az + z) / 2);
    path.arcTo(x, z, bx, bz, Math.min(radius, (Math.min(before, after) / 2) * tanHalfAngle));
  });
  path.closePath();
  return path;
}

/** Draw in world coordinates; line widths, corners, and patterns keep their screen size. */
export function drawResourceAreas(ctx: CanvasRenderingContext2D, areas: CityMapResourceArea[], zoom: number): void {
  // Double the pattern in steps so that it stays fixed to the ground while zooming.
  const tileMeters = 2 ** Math.floor(Math.log2(TILE_MAX_PX / zoom));
  ctx.save();
  ctx.setLineDash([]);
  ctx.lineJoin = "round";
  for (const { productId, polygon } of areas) {
    const path = roundedOutline(polygon, CORNER_PX / zoom);
    const color = resourceColor(productId);
    ctx.strokeStyle = RIM_COLOR;
    ctx.lineWidth = (LINE_PX + RIM_PX * 2) / zoom;
    ctx.stroke(path);
    ctx.globalAlpha = FILL_ALPHA;
    ctx.fillStyle = color;
    ctx.fill(path);
    const pattern = ctx.createPattern(tileOf(productId), "repeat");
    if (pattern) {
      pattern.setTransform({ a: tileMeters / TILE_SIZE, d: tileMeters / TILE_SIZE });
      ctx.globalAlpha = PATTERN_ALPHA;
      ctx.fillStyle = pattern;
      ctx.fill(path);
    }
    ctx.globalAlpha = 1;
    ctx.strokeStyle = color;
    ctx.lineWidth = LINE_PX / zoom;
    ctx.stroke(path);
  }
  ctx.restore();
}
