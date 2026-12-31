// Unity の HeatMapColors と同じ順で、良好度 0・25・50・75・100% の色を並べる。
// 設定変更時は開いているウィンドウの凡例とメーターを CSS 変数で一緒に切り替える。
export const INDICATOR_COLORS = [
  "#ff4444",
  "#ff861b",
  "var(--indicator-mid, #ffde32)",
  "var(--indicator-high, #a4ea24)",
  "var(--indicator-good, #00ff00)",
] as const;

/** Dispatched on window after the palette changes, for canvases that must redraw with the new colors. */
export const INDICATOR_PALETTE_EVENT = "indicator-palette-changed";

export function applyIndicatorPalette(redBlue: boolean) {
  const style = document.documentElement.style;
  style.setProperty("--indicator-mid", redBlue ? "#fff2c2" : "");
  style.setProperty("--indicator-high", redBlue ? "#50d9ff" : "");
  style.setProperty("--indicator-good", redBlue ? "#3296ff" : "");
  window.dispatchEvent(new Event(INDICATOR_PALETTE_EVENT));
}

/** INDICATOR_COLORS as RGB values, because canvas styles do not resolve CSS variables. */
export function resolveIndicatorStops(): number[][] {
  const style = window.getComputedStyle(document.documentElement);
  return INDICATOR_COLORS.map((color) => {
    const variable = /^var\((--[\w-]+), (#[0-9a-f]{6})\)$/.exec(color);
    const hex = variable ? style.getPropertyValue(variable[1]).trim() || variable[2] : color;
    return [1, 3, 5].map((i) => parseInt(hex.slice(i, i + 2), 16));
  });
}

export function indicatorColor(goodness: number): string {
  if (Number.isNaN(goodness)) return INDICATOR_COLORS[0];
  const last = INDICATOR_COLORS.length - 1;
  const position = Math.max(0, Math.min(1, goodness)) * last;
  const i = Math.floor(position);
  if (position === i) return INDICATOR_COLORS[i];
  return `color-mix(in srgb, ${INDICATOR_COLORS[i]}, ${INDICATOR_COLORS[i + 1]} ${(position - i) * 100}%)`;
}
