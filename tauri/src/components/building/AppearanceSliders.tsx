import { useTranslation } from "react-i18next";
import { BUILDING_COLOR_KEYS, type BuildingColors } from "./BuildingColorPickers";
import "./AppearanceSliders.css";

/**
 * Appearance variant sliders (visual_variant1/2/3), shared by the appearance window and the footprint editor.
 * visual_variant selects one exterior model by its weight (ModelWeights in Unity). Building types have up to 20 models,
 * so stop every 1/20 of the 0-1000 scale: each model can then be reached and no two stops differ only by rounding.
 */
const APPEARANCE_SLIDERS = [
  { key: "visual_variant", step: 50 },
  { key: "visual_variant2", step: 1 },
  { key: "visual_variant3", step: 1 },
] as const;

export type AppearanceKey = (typeof APPEARANCE_SLIDERS)[number]["key"];
/** A building's appearance values: the sliders' variants and the colors (BuildingColorPickers). */
export type Appearance = Record<AppearanceKey, number> & BuildingColors;
export const APPEARANCE_KEYS: readonly (keyof Appearance)[] = [...APPEARANCE_SLIDERS.map(({ key }) => key), ...BUILDING_COLOR_KEYS];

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
