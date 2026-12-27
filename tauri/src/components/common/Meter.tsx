/**
 * Generic meter component
 *
 * Visualizes proportions from 0.0 to 1.0 as horizontal bars.
 * 耐久度や利用率などの良好度を地図と同じ連続した色で示す。
 *
 * Above 1.0 (capacity overflow, etc.), cap the bar at 100% without rescaling and surround it
 * with a magenta glow. Keeping the scale fixed preserves comparison with neighboring meters.
 * Callers can add numeric values when the degree of overflow should be visible.
 */

import { indicatorColor } from "../../utils/indicatorScale";
import "./Meter.css";

/**
 * Value polarity: "positive" means higher is better (durability, fulfillment, etc.);
 * "negative" means higher is worse (noise, air pollution, crime, etc.), reversing color mapping.
 */
export type MeterPolarity = "positive" | "negative" | "neutral";

type MeterProps = {
  /** Proportion from 0.0 to 1.0. Clamp negatives to 0; cap above 1 at 100% and indicate overflow. */
  value: number;
  /** Label to the left of the meter. */
  label?: string;
  /** Value polarity (default "positive"). Bar length represents the value itself for either polarity. */
  polarity?: MeterPolarity;
  /** Explicit fill color. If omitted, derive automatically from value (getMeterColor). */
  color?: string;
};

/** 円形ゲージも同じ極性で配色する。 */
export function getMeterColor(value: number, polarity: MeterPolarity = "positive"): string {
  // 地区別の人口など、大小だけを比べる棒には良否のグラデーションを付けない。
  if (polarity === "neutral") return "var(--indicator-good, var(--ui-good))";
  return indicatorColor(polarity === "negative" ? 1 - value : value);
}

export function Meter({ value, label, polarity = "positive", color }: MeterProps) {
  const clampedValue = Math.max(0, Math.min(1, value));
  const percentage = Math.round(clampedValue * 100);
  const fillColor = color ?? getMeterColor(clampedValue, polarity);
  const isOverflow = value > 1;

  return (
    <div className="meter">
      {label && <span className="meter-label">{label}</span>}
      <div className={isOverflow ? "meter-bar meter-bar--overflow" : "meter-bar"}>
        <div
          className="meter-fill"
          style={{
            width: `${percentage}%`,
            backgroundColor: fillColor,
          }}
        />
      </div>

    </div>
  );
}
