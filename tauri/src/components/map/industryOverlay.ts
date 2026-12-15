/**
 * Industry agglomeration overlay for CityMapCanvas.
 *
 * Plots map-symbol SVG icons for active businesses and facilities, clustering nearby markers
 * in screen space so dense districts grow in icon size and show a count badge, and expand into
 * individual sites as the user zooms in.
 */

import {
  INDUSTRY_AGRICULTURE,
  INDUSTRY_MINING,
  INDUSTRY_MANUFACTURING,
  INDUSTRY_UTILITIES,
  INDUSTRY_CONSTRUCTION,
  INDUSTRY_TRADE,
  INDUSTRY_TRANSPORT,
  INDUSTRY_ACCOMMODATION,
  INDUSTRY_INFORMATION,
  INDUSTRY_REAL_ESTATE,
  INDUSTRY_BUSINESS_SERVICES,
  INDUSTRY_GOVERNMENT,
  INDUSTRY_HEALTH,
  INDUSTRY_OTHER_SERVICES,
} from "../../constants";
import { MAP_SYMBOLS, type MapSymbol } from "./mapSymbols";

/** One aggregated location returned by GET /api/v1/city/industry-locations. */
export type IndustryLocation = {
  x: number;
  z: number;
  industry: number;
  variant: number;
  count: number;
};

export type IndustryStyle = {
  symbol: MapSymbol;
  color: string;
};

/** Screen-space cluster ready for rendering. */
export type IndustryCluster = {
  /** Screen X (CSS px). */
  sx: number;
  /** Screen Y (CSS px). */
  sy: number;
  industry: number;
  count: number;
  radius: number;
};

export type IndustryOptionSummary = {
  totalCount: number;
  /** Industry ID -> total active count, ordered by INDUSTRY_* ID ascending. */
  industries: { industry: number; count: number }[];
  /** Variant entries with counts, ordered by industry ascending then count descending. */
  variants: { industry: number; variant: number; count: number }[];
};

/** Map-symbol icon and badge color for each INDUSTRY_* classification. */
export const INDUSTRY_STYLES: Record<number, IndustryStyle> = {
  [INDUSTRY_AGRICULTURE]: { symbol: "industryAgriculture", color: "#2e8b57" },
  [INDUSTRY_MINING]: { symbol: "industryMining", color: "#7c5338" },
  [INDUSTRY_MANUFACTURING]: { symbol: "industryManufacturing", color: "#2563eb" },
  [INDUSTRY_UTILITIES]: { symbol: "industryUtilities", color: "#d97706" },
  [INDUSTRY_CONSTRUCTION]: { symbol: "industryConstruction", color: "#b45309" },
  [INDUSTRY_TRADE]: { symbol: "industryTrade", color: "#e11d48" },
  [INDUSTRY_TRANSPORT]: { symbol: "industryTransport", color: "#0d9488" },
  [INDUSTRY_ACCOMMODATION]: { symbol: "industryAccommodation", color: "#ea580c" },
  [INDUSTRY_INFORMATION]: { symbol: "industryInformation", color: "#7c3aed" },
  [INDUSTRY_REAL_ESTATE]: { symbol: "industryRealEstate", color: "#475569" },
  [INDUSTRY_BUSINESS_SERVICES]: { symbol: "industryBusinessServices", color: "#4f46e5" },
  [INDUSTRY_GOVERNMENT]: { symbol: "industryGovernment", color: "#1d4ed8" },
  [INDUSTRY_HEALTH]: { symbol: "industryHealth", color: "#dc2626" },
  [INDUSTRY_OTHER_SERVICES]: { symbol: "industryOtherServices", color: "#c026d3" },
};

const FALLBACK_STYLE: IndustryStyle = { symbol: "generic", color: "#64748b" };

export function industryStyle(industry: number): IndustryStyle {
  return INDUSTRY_STYLES[industry] ?? FALLBACK_STYLE;
}

/** Filter locations by optional industry classification and optional variant ID. */
export function filterIndustryLocations(
  locations: readonly IndustryLocation[],
  industry: number | null,
  variant: number | null
): IndustryLocation[] {
  return locations.filter((loc) => {
    if (industry !== null && loc.industry !== industry) return false;
    if (variant !== null && loc.variant !== variant) return false;
    return true;
  });
}

/** Summarize citywide industry and variant counts for dropdowns and legends. */
export function summarizeIndustryOptions(locations: readonly IndustryLocation[]): IndustryOptionSummary {
  const industryCounts = new Map<number, number>();
  const variantEntries = new Map<number, { industry: number; variant: number; count: number }>();
  let totalCount = 0;

  for (const loc of locations) {
    if (loc.count <= 0) continue;
    totalCount += loc.count;
    industryCounts.set(loc.industry, (industryCounts.get(loc.industry) ?? 0) + loc.count);
    const existing = variantEntries.get(loc.variant);
    if (existing) {
      existing.count += loc.count;
    } else {
      variantEntries.set(loc.variant, { industry: loc.industry, variant: loc.variant, count: loc.count });
    }
  }

  const industries = [...industryCounts.entries()]
    .sort((a, b) => a[0] - b[0])
    .map(([industry, count]) => ({ industry, count }));

  const variants = [...variantEntries.values()].sort(
    (a, b) => a.industry - b.industry || b.count - a.count || a.variant - b.variant
  );

  return { totalCount, industries, variants };
}

/** Icon badge radius (CSS px) scaling logarithmically with cluster count. */
export function industryClusterRadius(count: number): number {
  if (count <= 1) return 11;
  return Math.min(22, 11 + Math.log2(count) * 3.2);
}

/** Format large cluster counts compactly for the corner badge. */
export function formatClusterCount(count: number): string {
  if (count >= 1000) return `${Math.floor(count / 1000)}k+`;
  return String(count);
}

const MERGE_RADIUS_PX = 34;
const VIEWPORT_MARGIN_PX = 48;

type MutableCluster = {
  industry: number;
  sumX: number;
  sumY: number;
  count: number;
  sx: number;
  sy: number;
};

/**
 * Cluster industry locations in screen space for the current view.
 *
 * Points of the same industry within MERGE_RADIUS_PX merge into a single weighted-centroid
 * cluster so dense districts display larger icons with total counts. When multiple industries
 * are shown simultaneously ("all industries"), overlapping clusters of different industries
 * keep the largest cluster on top and drop fully obscured ones until the user zooms in.
 */
export function clusterIndustryLocations(
  locations: readonly IndustryLocation[],
  view: { offsetX: number; offsetY: number; zoom: number },
  width: number,
  height: number
): IndustryCluster[] {
  if (locations.length === 0 || width <= 0 || height <= 0) return [];

  const grid = new Map<string, MutableCluster[]>();
  const allClusters: MutableCluster[] = [];
  const mergeSq = MERGE_RADIUS_PX * MERGE_RADIUS_PX;

  const cellKey = (industry: number, gx: number, gy: number) => `${industry}:${gx}:${gy}`;

  for (const loc of locations) {
    if (loc.count <= 0) continue;
    const sx = (loc.x - view.offsetX) * view.zoom;
    const sy = (view.offsetY - loc.z) * view.zoom;
    if (
      sx < -VIEWPORT_MARGIN_PX ||
      sy < -VIEWPORT_MARGIN_PX ||
      sx > width + VIEWPORT_MARGIN_PX ||
      sy > height + VIEWPORT_MARGIN_PX
    ) {
      continue;
    }

    const gx = Math.floor(sx / MERGE_RADIUS_PX);
    const gy = Math.floor(sy / MERGE_RADIUS_PX);
    let nearest: MutableCluster | null = null;
    let bestDistSq = mergeSq;

    for (let dx = -1; dx <= 1; dx++) {
      for (let dy = -1; dy <= 1; dy++) {
        const bucket = grid.get(cellKey(loc.industry, gx + dx, gy + dy));
        if (!bucket) continue;
        for (const candidate of bucket) {
          const ddx = candidate.sx - sx;
          const ddy = candidate.sy - sy;
          const distSq = ddx * ddx + ddy * ddy;
          if (distSq < bestDistSq) {
            bestDistSq = distSq;
            nearest = candidate;
          }
        }
      }
    }

    if (nearest) {
      nearest.sumX += sx * loc.count;
      nearest.sumY += sy * loc.count;
      nearest.count += loc.count;
      nearest.sx = nearest.sumX / nearest.count;
      nearest.sy = nearest.sumY / nearest.count;
    } else {
      const cluster: MutableCluster = {
        industry: loc.industry,
        sumX: sx * loc.count,
        sumY: sy * loc.count,
        count: loc.count,
        sx,
        sy,
      };
      allClusters.push(cluster);
      const key = cellKey(loc.industry, gx, gy);
      const bucket = grid.get(key);
      if (bucket) bucket.push(cluster);
      else grid.set(key, [cluster]);
    }
  }

  // Largest clusters take priority so key industrial hubs remain visible when viewing all industries.
  allClusters.sort((a, b) => b.count - a.count || a.industry - b.industry || a.sx - b.sx || a.sy - b.sy);

  const placed: IndustryCluster[] = [];
  for (const c of allClusters) {
    const radius = industryClusterRadius(c.count);
    let overlapsOtherIndustry = false;
    for (const p of placed) {
      if (p.industry === c.industry) continue;
      const minDist = (p.radius + radius) * 0.85;
      const dx = p.sx - c.sx;
      const dy = p.sy - c.sy;
      if (dx * dx + dy * dy < minDist * minDist) {
        overlapsOtherIndustry = true;
        break;
      }
    }
    if (!overlapsOtherIndustry) {
      placed.push({ sx: c.sx, sy: c.sy, industry: c.industry, count: c.count, radius });
    }
  }

  return placed;
}

const symbolPaths = new Map<MapSymbol, Path2D>();

function getSymbolPath(symbol: MapSymbol): Path2D {
  let path = symbolPaths.get(symbol);
  if (!path) {
    path = new Path2D(MAP_SYMBOLS[symbol]);
    symbolPaths.set(symbol, path);
  }
  return path;
}

/**
 * Draw clustered industry icons over the map canvas.
 * Cancels the map's Y-flipped world transform to render crisp screen-pixel icons and count badges.
 */
export function drawIndustryOverlay(
  ctx: CanvasRenderingContext2D,
  view: { offsetX: number; offsetY: number; zoom: number },
  width: number,
  height: number,
  locations: readonly IndustryLocation[]
): void {
  const clusters = clusterIndustryLocations(locations, view, width, height);
  if (clusters.length === 0) return;

  // Draw smaller markers first so larger agglomeration hubs sit cleanly on top.
  clusters.sort((a, b) => a.count - b.count || b.industry - a.industry);

  ctx.save();
  ctx.translate(view.offsetX, view.offsetY);
  ctx.scale(1 / view.zoom, -1 / view.zoom);
  ctx.setLineDash([]);
  ctx.lineJoin = "round";
  ctx.lineCap = "round";

  for (const cluster of clusters) {
    const { sx, sy, radius, count, industry } = cluster;
    const style = industryStyle(industry);

    // Marker circle with subtle shadow and white border (matching textbook / map-symbol pins).
    ctx.save();
    ctx.shadowColor = "rgba(15, 23, 42, 0.28)";
    ctx.shadowBlur = 4;
    ctx.shadowOffsetY = 1.5;
    ctx.beginPath();
    ctx.arc(sx, sy, radius, 0, Math.PI * 2);
    ctx.fillStyle = style.color;
    ctx.fill();
    ctx.restore();

    ctx.beginPath();
    ctx.arc(sx, sy, radius, 0, Math.PI * 2);
    ctx.strokeStyle = "#ffffff";
    ctx.lineWidth = 2.5;
    ctx.stroke();

    // Centered white SVG map symbol scaled with badge size.
    const iconSize = radius * 1.25;
    const path = getSymbolPath(style.symbol);
    ctx.save();
    ctx.translate(sx - iconSize / 2, sy - iconSize / 2);
    ctx.scale(iconSize / 24, iconSize / 24);
    ctx.strokeStyle = "#ffffff";
    ctx.lineWidth = 2.2;
    ctx.stroke(path);
    ctx.restore();

    // Agglomeration count pill at bottom-right when multiple businesses cluster together.
    if (count > 1) {
      const label = formatClusterCount(count);
      ctx.font = "700 10px system-ui, sans-serif";
      const textWidth = ctx.measureText ? ctx.measureText(label).width : label.length * 6;
      const pillW = Math.max(16, textWidth + 7);
      const pillH = 14;
      const bx = sx + radius * 0.68;
      const by = sy + radius * 0.68;
      const px = bx - pillW / 2;
      const py = by - pillH / 2;
      const r = pillH / 2;

      ctx.beginPath();
      ctx.moveTo(px + r, py);
      ctx.lineTo(px + pillW - r, py);
      ctx.arcTo(px + pillW, py, px + pillW, py + pillH, r);
      ctx.arcTo(px + pillW, py + pillH, px, py + pillH, r);
      ctx.lineTo(px + r, py + pillH);
      ctx.arcTo(px, py + pillH, px, py, r);
      ctx.arcTo(px, py, px + pillW, py, r);
      ctx.closePath();

      ctx.fillStyle = "#1e293b";
      ctx.fill();
      ctx.strokeStyle = "#ffffff";
      ctx.lineWidth = 1.6;
      ctx.stroke();

      ctx.fillStyle = "#ffffff";
      ctx.textAlign = "center";
      ctx.textBaseline = "middle";
      ctx.fillText(label, bx, by + 0.5);
    }
  }

  ctx.restore();
}
