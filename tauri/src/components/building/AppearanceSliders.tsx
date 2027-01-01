import { useTranslation } from "react-i18next";
import { BUILDING_COLOR_KEYS, type BuildingColors } from "./BuildingColorPickers";
import "./AppearanceSliders.css";

/**
 * Appearance variant sliders (visual_variant1/2/3), shared by the appearance window and the footprint editor.
 * The 0-1000 scale matches Unity's appearance selection number (floor of value × 1000).
 */
const APPEARANCE_SLIDERS = ["visual_variant", "visual_variant2", "visual_variant3"] as const;

export type AppearanceKey = (typeof APPEARANCE_SLIDERS)[number];
/** A building's appearance values: the sliders' variants and the colors (BuildingColorPickers). */
export type Appearance = Record<AppearanceKey, number> & BuildingColors;
export const APPEARANCE_KEYS: readonly (keyof Appearance)[] = [...APPEARANCE_SLIDERS, ...BUILDING_COLOR_KEYS];

export function AppearanceSliders({ value, onChange }: {
  value: Appearance;
  onChange: (key: AppearanceKey, value: number) => void;
}) {
  const { t } = useTranslation();
  return (
    <div className="appearance-sliders">
      {APPEARANCE_SLIDERS.map((key, index) => (
        <label key={key} className="appearance-slider-row">
          <span className="appearance-slider-label">
            {t("building_appearance.variantLabel", { index: index + 1 })}
          </span>
          <input
            type="range"
            className="appearance-slider"
            min={0}
            max={1000}
            value={Math.floor(value[key] * 1000)}
            onChange={(e) => onChange(key, Number(e.target.value) / 1000)}
          />
        </label>
      ))}
    </div>
  );
}
