import { useTranslation } from "react-i18next";
import { BUILDING_COLOR1_PALETTE, BUILDING_COLOR2_PALETTE } from "../../constants";
import { ColorSwatchPicker } from "../common/ColorSwatchPicker";
import "./BuildingColorPickers.css";

/**
 * Building color pickers (colors 1 and 2), shared by the appearance window and the footprint editor.
 * The presets are the palettes the core draws a new building's colors from; other colors can be typed in.
 * Unity paints the model's SLOT_COLOR1 / SLOT_COLOR2 parts with them.
 */
const BUILDING_COLORS = [
  { key: "color1", presets: BUILDING_COLOR1_PALETTE },
  { key: "color2", presets: BUILDING_COLOR2_PALETTE },
] as const;

export type BuildingColorKey = (typeof BUILDING_COLORS)[number]["key"];
/** Colors as "#rrggbb". The API returns them in uppercase, which the core also accepts. */
export type BuildingColors = Record<BuildingColorKey, string>;
export const BUILDING_COLOR_KEYS: readonly BuildingColorKey[] = BUILDING_COLORS.map(({ key }) => key);

/** Colors of a new building, drawn from the palettes the same way the core draws them. */
export function randomBuildingColors(): BuildingColors {
  const pick = (palette: readonly string[]) => palette[Math.floor(Math.random() * palette.length)].toLowerCase();
  return { color1: pick(BUILDING_COLOR1_PALETTE), color2: pick(BUILDING_COLOR2_PALETTE) };
}

export function BuildingColorPickers({ value, onChange }: {
  value: BuildingColors;
  onChange: (key: BuildingColorKey, hex: string) => void;
}) {
  const { t } = useTranslation();
  return (
    <div className="building-color-pickers">
      {BUILDING_COLORS.map(({ key, presets }, index) => (
        <div key={key} className="building-color-row">
          <span className="building-color-label">{t("building_appearance.colorLabel", { index: index + 1 })}</span>
          <ColorSwatchPicker value={value[key].toLowerCase()} presets={presets} onChange={(hex) => onChange(key, hex)} />
        </div>
      ))}
    </div>
  );
}
