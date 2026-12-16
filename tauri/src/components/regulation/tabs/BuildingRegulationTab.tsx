/**
 * 建築規制タブ
 *
 * 駐車場の附置義務（都市一律、今後の新築テナント建物に適用）と、
 * 公共建物・道路の補修を開始する耐久度閾値、夜景の航空障害灯の設置高さを扱う。
 * 割合の値は API では 0〜1 の比率、UI では 0〜100 の百分率で表示・編集する。
 */

import { useCallback } from "react";
import { useTranslation } from "react-i18next";
import type { BuildingRegKey, RegulationsData } from "../regulationTypes";
import { RegulationNumberRow, RegulationSection } from "../RegulationForm";

/** 保存ペイロードと変更検知で扱う建築規制キー */
export const BUILDING_REG_KEYS: BuildingRegKey[] = ["required_parking_ratio"];

/** 補修閾値の対象。道路と公共建物で個別に持つ。 */
export type RepairTarget = "building" | "path";

/** 浮動小数点誤差（例: 30.000000000000004）を避けるため小数第2位で丸めて百分率へ変換する。 */
function ratioToPercent(apiValue: number): number {
  return Math.round(apiValue * 100 * 100) / 100;
}

const REPAIR_ROWS: { target: RepairTarget; labelKey: string }[] = [
  { target: "building", labelKey: "regulation.repairThresholdBuilding" },
  { target: "path", labelKey: "regulation.repairThresholdPath" },
];

export function BuildingRegulationTab({
  cityRegulations,
  pendingRegulations,
  onRegulationChange,
  cityRepair,
  pendingRepair,
  onRepairChange,
  lightHeight,
  lightHeightModified,
  onLightHeightChange,
}: {
  /** Saved values retrieved from the API */
  cityRegulations: RegulationsData;
  /** Draft values in API units; absent keys display saved values. */
  pendingRegulations: Partial<RegulationsData>;
  /** Report values already converted to API units. */
  onRegulationChange: (key: BuildingRegKey, apiValue: number) => void;
  /** Saved repair thresholds (0–100 percentages) */
  cityRepair: Record<RepairTarget, number>;
  /** Draft repair thresholds; null for unedited targets. */
  pendingRepair: Record<RepairTarget, number | null>;
  onRepairChange: (target: RepairTarget, value: number) => void;
  lightHeight: number | "";
  lightHeightModified: boolean;
  onLightHeightChange: (height: number | "") => void;
}) {
  const { t } = useTranslation();

  const parkingValue = pendingRegulations.required_parking_ratio ?? cityRegulations.required_parking_ratio;

  const handleParkingChange = useCallback(
    (rawValue: string) => {
      const parsed = parseFloat(rawValue);
      if (isNaN(parsed) || parsed < 0) return;
      onRegulationChange("required_parking_ratio", parsed / 100);
    },
    [onRegulationChange],
  );

  const handleRepairChange = useCallback(
    (target: RepairTarget, rawValue: string) => {
      const parsed = parseFloat(rawValue);
      if (isNaN(parsed) || parsed < 0 || parsed > 100) return;
      onRepairChange(target, parsed);
    },
    [onRepairChange],
  );

  return (
    <>
      <RegulationSection title={t("regulation.parkingTitle")}>
        <div className="regulation-building-list">
          <RegulationNumberRow
            label={t("regulation.requiredParkingRatio")}
            unit={t("parcel.unitPercent")}
            value={ratioToPercent(parkingValue)}
            modified={parkingValue !== cityRegulations.required_parking_ratio}
            max={99} // 100%だと貸せる床が残らずコアが拒否するため上限を99%にする
            step={1}
            onChange={handleParkingChange}
          />
        </div>
      </RegulationSection>

      <RegulationSection title={t("regulation.repairTitle")} description={t("regulation.repairDescription")}>
        <div className="regulation-building-list">
          {REPAIR_ROWS.map((row) => {
            const value = pendingRepair[row.target] ?? cityRepair[row.target];
            return (
              <RegulationNumberRow
                key={row.target}
                label={t(row.labelKey)}
                unit={t("parcel.unitPercent")}
                value={value}
                modified={value !== cityRepair[row.target]}
                max={100}
                step={5}
                onChange={(raw) => handleRepairChange(row.target, raw)}
              />
            );
          })}
        </div>
      </RegulationSection>

      <RegulationSection title={t("weather.nightView")} description={t("regulation.obstructionLightDescription")}>
        <div className="regulation-building-list">
          <RegulationNumberRow
            label={t("regulation.obstructionLightHeight")}
            unit={t("parcel.unitMeter")}
            value={lightHeight}
            modified={lightHeightModified}
            step={1}
            onChange={(raw) => {
              if (raw === "") return onLightHeightChange("");
              const height = Number(raw);
              if (Number.isInteger(height) && height >= 0 && height <= 2 ** 31 - 1) onLightHeightChange(height);
            }}
          />
        </div>
      </RegulationSection>
    </>
  );
}
