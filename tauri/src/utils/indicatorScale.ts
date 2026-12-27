// Unity の HeatMapColors と同じ順で、良好度 0・25・50・75・100% の色を並べる。
// 設定変更時は開いているウィンドウの凡例とメーターを CSS 変数で一緒に切り替える。
export const INDICATOR_COLORS = [
  "#ff4444",
  "#ff861b",
  "var(--indicator-mid, #ffde32)",
  "var(--indicator-high, #a4ea24)",
  "var(--indicator-good, #00ff00)",
] as const;

export function applyIndicatorPalette(redBlue: boolean) {
  const style = document.documentElement.style;
  style.setProperty("--indicator-mid", redBlue ? "#fff2c2" : "");
  style.setProperty("--indicator-high", redBlue ? "#50d9ff" : "");
  style.setProperty("--indicator-good", redBlue ? "#3296ff" : "");
}

export function indicatorColor(goodness: number): string {
  if (Number.isNaN(goodness)) return INDICATOR_COLORS[0];
  const last = INDICATOR_COLORS.length - 1;
  const position = Math.max(0, Math.min(1, goodness)) * last;
  const i = Math.floor(position);
  if (position === i) return INDICATOR_COLORS[i];
  return `color-mix(in srgb, ${INDICATOR_COLORS[i]}, ${INDICATOR_COLORS[i + 1]} ${(position - i) * 100}%)`;
}
