/**
 * Parcel-level choropleth overlay (floor count and land price per m²) for CityMapCanvas.
 *
 * Maps each parcel's value onto a white-to-red ramp using the citywide min–max range reported
 * by GET /api/v1/city/parcel-metrics/{kind}. Grouping parcels into quantized color bins keeps
 * canvas draw calls bounded even in large cities.
 */

export type ParcelMetricKind = "none" | "floors" | "land_price";
export type ParcelMetricActiveKind = Exclude<ParcelMetricKind, "none">;

/** Response from GET /api/v1/city/parcel-metrics/{kind}. */
export type ParcelMetricResponse = {
  kind: ParcelMetricActiveKind;
  min: number;
  max: number;
  count: number;
  values: number[];
  polygons: [number, number][][];
};

/** Legend summary reported to parent controls. */
export type ParcelMetricStats = {
  kind: ParcelMetricActiveKind;
  /** Lower bound of the color ramp (fixed to 1 for floors so 1-story buildings stay white). */
  min: number;
  max: number;
  count: number;
};

/** Pre-grouped Path2D layers built once per fetch for fast pan/zoom rendering. */
export type ParcelMetricRender = {
  kind: ParcelMetricActiveKind;
  stats: ParcelMetricStats;
  bands: { path: Path2D; color: string }[];
  outlinePath: Path2D | null;
};

/** White-to-red ramp (low = white, high = deep red). */
export const PARCEL_METRIC_RAMP: [number, number, number][] = [
  [255, 255, 255],
  [254, 202, 202],
  [239, 68, 68],
  [185, 28, 28],
];

/** Subtle parcel outline stroke so white (1F / lowest land price) parcels remain visible against the map. */
export const PARCEL_METRIC_OUTLINE = "rgba(100, 116, 139, 0.35)";

/** Number of color bins. Endpoints map strictly to t=0 (white) and t=1 (deep red). */
const BIN_COUNT = 24;

function rampColor(stops: [number, number, number][], t: number): string {
  const clamped = Math.max(0, Math.min(1, t));
  const seg = (stops.length - 1) * clamped;
  const i = Math.min(stops.length - 2, Math.floor(seg));
  const f = seg - i;
  const a = stops[i];
  const b = stops[i + 1];
  const ch = (k: number) => Math.round(a[k] + (b[k] - a[k]) * f);
  return `rgb(${ch(0)}, ${ch(1)}, ${ch(2)})`;
}

const BIN_COLORS: string[] = Array.from({ length: BIN_COUNT }, (_, i) =>
  rampColor(PARCEL_METRIC_RAMP, BIN_COUNT > 1 ? i / (BIN_COUNT - 1) : 0)
);

/** CSS stop colors for legend gradient bars, matching map fills exactly. */
export function getParcelMetricRampStops(): string[] {
  return PARCEL_METRIC_RAMP.map(([r, g, b]) => `rgb(${r}, ${g}, ${b})`);
}

/**
 * Resolve the scale domain [domainMin, domainMax] for normalization and legend endpoints.
 * Floors anchor the white end at 1F so 1-story buildings are always white even if taller
 * buildings dominate, while still scaling the red end to the city's tallest building.
 */
export function parcelMetricDomain(
  kind: ParcelMetricActiveKind,
  min: number,
  max: number,
  count: number
): { min: number; max: number } {
  if (count <= 0) return { min: 0, max: 0 };
  if (kind === "floors") {
    return { min: Math.min(1, min), max: Math.max(1, max) };
  }
  return { min, max };
}

/** Normalize a raw value onto [0, 1] within the resolved domain. */
export function normalizeParcelMetric(value: number, domainMin: number, domainMax: number): number {
  const span = domainMax - domainMin;
  if (span <= 0) return 0;
  return Math.max(0, Math.min(1, (value - domainMin) / span));
}

/** Quantize a normalized [0, 1] value to a bin index where 0 is pure white and BIN_COUNT-1 is deep red. */
export function parcelMetricBinIndex(t: number): number {
  return Math.max(0, Math.min(BIN_COUNT - 1, Math.round(t * (BIN_COUNT - 1))));
}

/** Build Path2D fill bins and a combined outline path from an API response. */
export function buildParcelMetricRender(data: ParcelMetricResponse): ParcelMetricRender {
  const domain = parcelMetricDomain(data.kind, data.min, data.max, data.count);
  const stats: ParcelMetricStats = {
    kind: data.kind,
    min: domain.min,
    max: domain.max,
    count: data.count,
  };
  const n = Math.min(data.values.length, data.polygons.length);
  if (n === 0) {
    return { kind: data.kind, stats, bands: [], outlinePath: null };
  }

  const binPaths = new Map<number, Path2D>();
  const outline = new Path2D();
  let hasGeometry = false;

  for (let i = 0; i < n; i++) {
    const poly = data.polygons[i];
    if (!poly || poly.length < 3) continue;
    const t = normalizeParcelMetric(data.values[i], domain.min, domain.max);
    const bin = parcelMetricBinIndex(t);
    let path = binPaths.get(bin);
    if (!path) {
      path = new Path2D();
      binPaths.set(bin, path);
    }
    path.moveTo(poly[0][0], poly[0][1]);
    outline.moveTo(poly[0][0], poly[0][1]);
    for (let j = 1; j < poly.length; j++) {
      path.lineTo(poly[j][0], poly[j][1]);
      outline.lineTo(poly[j][0], poly[j][1]);
    }
    path.closePath();
    outline.closePath();
    hasGeometry = true;
  }

  const bands = [...binPaths.entries()]
    .sort((a, b) => a[0] - b[0])
    .map(([bin, path]) => ({ path, color: BIN_COLORS[bin] }));

  return {
    kind: data.kind,
    stats,
    bands,
    outlinePath: hasGeometry ? outline : null,
  };
}
