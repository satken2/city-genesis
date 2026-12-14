/**
 * Compute a Google Maps-style metric scale bar (label and screen pixel width) from the canvas zoom.
 *
 * In CityMapCanvas, 1 world unit equals 1 meter and zoom is CSS pixels per meter, so a world distance d (m)
 * spans d * zoom CSS pixels. Pick the largest 1-2-5 step whose screen length fits within maxWidthPx so the bar
 * stays between 40% and 100% of maxWidthPx across all zoom levels.
 */

export type MapScale = {
  /** World distance represented by the bar (meters). */
  meters: number;
  /** Bar length on screen (CSS pixels). */
  widthPx: number;
  /** Formatted metric label (e.g. "100 m", "1 km"). */
  label: string;
};

/** Maximum screen width of the scale bar in CSS pixels. */
export const DEFAULT_SCALE_BAR_MAX_PX = 120;

function formatScaleDistance(meters: number): string {
  if (meters >= 1000) return `${Math.round(meters / 1000)} km`;
  if (meters >= 1) return `${Math.round(meters)} m`;
  if (meters >= 0.01) return `${Math.round(meters * 100)} cm`;
  return `${Math.round(meters * 1000)} mm`;
}

export function computeMapScale(zoom: number, maxWidthPx = DEFAULT_SCALE_BAR_MAX_PX): MapScale {
  const safeZoom = Number.isFinite(zoom) && zoom > 0 ? zoom : 1;
  const safeMaxPx = Number.isFinite(maxWidthPx) && maxWidthPx > 0 ? maxWidthPx : DEFAULT_SCALE_BAR_MAX_PX;
  const maxMeters = safeMaxPx / safeZoom;
  const exponent = Math.floor(Math.log10(maxMeters));
  const base = 10 ** exponent;
  const ratio = maxMeters / base;
  const step = ratio >= 10 ? 10 : ratio >= 5 ? 5 : ratio >= 2 ? 2 : 1;
  const meters = step * base;
  return {
    meters,
    widthPx: meters * safeZoom,
    label: formatScaleDistance(meters),
  };
}
