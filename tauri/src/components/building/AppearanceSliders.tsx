import { useTranslation } from "react-i18next";
import "./AppearanceSliders.css";

/**
 * Appearance variant sliders (visual_variant1/2/3), shared by the appearance window and the footprint editor.
 * The 0-1000 scale matches Unity's appearance selection number (floor of value × 1000). visual_variant selects
 * threshold folders in steps of 100, so allow only those stops.
 */
const APPEARANCE_SLIDERS = [
  { key: "visual_variant", step: 100 },
  { key: "visual_variant2", step: 1 },
  { key: "visual_variant3", step: 1 },
] as const;

export type AppearanceKey = (typeof APPEARANCE_SLIDERS)[number]["key"];
export type Appearance = Record<AppearanceKey, number>;
export const APPEARANCE_KEYS: readonly AppearanceKey[] = APPEARANCE_SLIDERS.map(({ key }) => key);

export function AppearanceSliders({ value, onChange }: {
  value: Appearance;
  onChange: (key: AppearanceKey, value: number) => void;
}) {
  const { t } = useTranslation();
  return (
    <div className="appearance-sliders">
      {APPEARANCE_SLIDERS.map(({ key, step }, index) => (
        <label key={key} className="appearance-slider-row">
          <span className="appearance-slider-label">
            {t("building_appearance.variantLabel", { index: index + 1 })}
          </span>
          <input
            type="range"
            className="appearance-slider"
            min={0}
            max={1000}
            step={step}
            value={Math.floor(Math.floor(value[key] * 1000) / step) * step}
            onChange={(e) => onChange(key, Number(e.target.value) / 1000)}
          />
        </label>
      ))}
    </div>
  );
}
