/**
 * Roadside lot section in the path construction panel.
 *
 * When a street is completed, the core divides each side into land parcels of the area chosen here (0 = none).
 * Left and right are relative to the drawing direction (first point → last point).
 * The panel owns the enabled flag and per-side areas, sending left_lot_area / right_lot_area with every street it creates.
 * Areas are chosen from the shared parcel size presets (plus "none" per side); manual numeric entry is not offered.
 */

import { useTranslation } from "react-i18next";
import type { PathMasterEntry } from "../../types";
import { SIZE_PRESETS } from "../parcel/parcelSizePresets";
import { resolveIntlLocale } from "../../utils/locale";
import "./PathConstructionPanel.css";

export type LotAreas = { left: number; right: number };

const PRESET_AREAS = SIZE_PRESETS.map((preset) => ({ nameKey: preset.nameKey, area: preset.width * preset.depth }));

/**
 * Default roadside parcel area for a street variant, chosen from SIZE_PRESETS by lane count:
 * 1–2 lanes (local streets) → 225 m², 4 lanes (arterials) → 900 m², 6+ lanes (major arterials) → 3,600 m².
 */
export function defaultLotAreaForVariant(variant: Pick<PathMasterEntry, "lanes"> | null | undefined): number {
  const lanes = variant?.lanes ?? 1;
  if (lanes >= 6) return PRESET_AREAS[3].area;
  if (lanes >= 4) return PRESET_AREAS[2].area;
  return PRESET_AREAS[1].area;
}

type Side = "left" | "right";

type PathLotSectionProps = {
  enabled: boolean;
  onEnabledChange: (enabled: boolean) => void;
  value: LotAreas;
  onChange: (value: LotAreas) => void;
};

export function PathLotSection({ enabled, onEnabledChange, value, onChange }: PathLotSectionProps) {
  const { t, i18n } = useTranslation();
  const locale = resolveIntlLocale(i18n.language);
  const formatArea = (area: number) => area.toLocaleString(locale, { maximumFractionDigits: 0 });

  const renderSide = (side: Side) => {
    const area = value[side];
    const presetIndex = PRESET_AREAS.findIndex((preset) => preset.area === area);
    // Keep non-preset values readable when editing an existing path created with a different area.
    const choice = area <= 0 ? "none" : presetIndex >= 0 ? String(presetIndex) : "custom";
    return (
      <label key={side} className="pc-settings-row pc-lot-side">
        <span className="pc-settings-label">{t(`path_construction.lots.${side}`)}</span>
        <select
          className="pc-select"
          value={choice}
          onChange={(event) => {
            const next = event.target.value;
            onChange({ ...value, [side]: next === "none" ? 0 : PRESET_AREAS[Number(next)].area });
          }}
        >
          <option value="none">{t("path_construction.lots.none")}</option>
          {PRESET_AREAS.map((preset, index) => (
            <option key={preset.nameKey} value={String(index)}>
              {t("path_construction.lots.preset", { name: t(preset.nameKey), area: formatArea(preset.area) })}
            </option>
          ))}
          {choice === "custom" && (
            <option value="custom">{t("path_construction.lots.custom", { area: formatArea(area) })}</option>
          )}
        </select>
      </label>
    );
  };

  return (
    <div className="pc-section">
      <div className="agent-detail-section-title">{t("path_construction.lots.title")}</div>
      <label className="pc-lot-toggle">
        <input
          type="checkbox"
          checked={enabled}
          onChange={(event) => onEnabledChange(event.currentTarget.checked)}
        />
        {t("path_construction.lots.create")}
      </label>
      {enabled && (
        <div className="pc-lot-sides">
          {(["left", "right"] as const).map(renderSide)}
        </div>
      )}
    </div>
  );
}
