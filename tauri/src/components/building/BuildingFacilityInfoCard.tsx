/**
 * Facility information card dispatcher
 *
 * "Facility information" card in the building construction panel. Unlike construction information,
 * its content varies with agent type (TYPE_STANDARD / TYPE_BUILDING / infrastructure producers, etc.).
 *
 * Only dispatch to dedicated child components by type, matching AgentDetailPanel's structure.
 * To add detailed information for another type, add one switch case and its child component.
 *
 * Currently:
 * - TYPE_STANDARD: StandardFacilityInfo (estimated production, employment, operating costs).
 * - Others: default fallback (null, omitting the card frame itself).
 */

import { useTranslation } from "react-i18next";
import type { AgentMasterEntry } from "../../types";
import { TYPE_STANDARD } from "../../constants";
import { Money } from "../common/Money";
import { resolveLedgerIcon } from "../../utils/ledgerIcon";
import { resolveIntlLocale } from "../../utils/locale";
import { useMasterData } from "../../contexts/MasterDataContext";
import "../common/ConstructionInfoCard.css";

/**
 * Format an approximate resident count for display: integer below 1,000, rounded to three significant
 * digits from 1,000 upward so rough capacity estimates stay easy to read without noisy trailing digits.
 */
export function formatApproxPeople(value: number, locale: string): string {
  const formatter = new Intl.NumberFormat(locale);
  if (!Number.isFinite(value) || value <= 0) return formatter.format(0);
  if (value < 1000) return formatter.format(Math.round(value));
  return formatter.format(Math.round(Number(value.toPrecision(3))));
}

/**
 * High-skill labor the facility needs at full utilization and the city's spare high-skill labor of that skill
 * (POST /buildings/construction-cost `high_skill_labor`). Both are in effective labor, the unit of employment slots.
 */
export type HighSkillLabor = { skill: number; required: number; spare: number };

/** Read `high_skill_labor` from the construction-cost response; null for facilities that need no high-skill workers. */
export function readHighSkillLabor(data: object): HighSkillLabor | null {
  const value = (data as Record<string, unknown>).high_skill_labor;
  return value != null && typeof value === "object" ? (value as HighSkillLabor) : null;
}

type BuildingFacilityInfoCardProps = {
  /** Master data for the selected variant, used to choose content by type. */
  variantData: AgentMasterEntry | null;
  /** Estimated maximum production for TYPE_STANDARD. */
  estimatedMaxProduction: number | null;
  /** Approximate city population served for infrastructure facilities (annual average climate, including commercial/industrial demand). */
  estimatedServedPopulation: number | null;
  /** Estimated employment for TYPE_STANDARD. */
  estimatedEmployment: number | null;
  /** High-skill labor needed and available for TYPE_STANDARD facilities that need high-skill workers. */
  highSkillLabor: HighSkillLabor | null;
  /** Estimated TYPE_STANDARD operating cost per epoch (labor + materials, with no rent for dedicated buildings). */
  estimatedOperatingCost: number | null;
  /** Operating cost breakdown: labor cost per epoch. */
  operatingWageCost: number | null;
  /** Operating cost breakdown: material cost per epoch. */
  operatingMaterialCost: number | null;
  /** Operating cost source budget category (LEDGER_*). Null if undefined. */
  operatingCostCategory: number | null;
  /** Whether construction cost is being fetched. */
  isCostLoading: boolean;
};

export function BuildingFacilityInfoCard({
  variantData,
  estimatedMaxProduction,
  estimatedServedPopulation,
  estimatedEmployment,
  highSkillLabor,
  estimatedOperatingCost,
  operatingWageCost,
  operatingMaterialCost,
  operatingCostCategory,
  isCostLoading,
}: BuildingFacilityInfoCardProps) {
  switch (variantData?.type) {
    case TYPE_STANDARD:
      return (
        <StandardFacilityInfo
          estimatedMaxProduction={estimatedMaxProduction}
          estimatedServedPopulation={estimatedServedPopulation}
          estimatedEmployment={estimatedEmployment}
          highSkillLabor={highSkillLabor}
          estimatedOperatingCost={estimatedOperatingCost}
          operatingWageCost={operatingWageCost}
          operatingMaterialCost={operatingMaterialCost}
          operatingCostCategory={operatingCostCategory}
          isCostLoading={isCostLoading}
        />
      );
    // Future: add case TYPE_BUILDING (floor breakdown), infrastructure producers (service areas), etc.
    default:
      return null;
  }
}

/* ---- TYPE_STANDARD (ordinary facility) information ---- */

type StandardFacilityInfoProps = {
  estimatedMaxProduction: number | null;
  estimatedServedPopulation: number | null;
  estimatedEmployment: number | null;
  highSkillLabor: HighSkillLabor | null;
  estimatedOperatingCost: number | null;
  operatingWageCost: number | null;
  operatingMaterialCost: number | null;
  operatingCostCategory: number | null;
  isCostLoading: boolean;
};

/**
 * Information for ordinary facilities (TYPE_STANDARD).
 *
 * Along with estimated production/employment at full operation, display recurring per-epoch
 * operating costs (labor + materials) with a breakdown. The construction-cost backend endpoint
 * uses calc_rough_cost, shared with new spawn evaluation. No rent is included for dedicated buildings.
 * If a source budget category (LEDGER_*) exists, also display its icon/label so players can
 * understand the recurring budget expense before building.
 * When the facility needs more high-skill labor than the city has spare, warn that it will not reach full
 * utilization. The core counts both with the same rule as its public facility proposals.
 */
function StandardFacilityInfo({
  estimatedMaxProduction,
  estimatedServedPopulation,
  estimatedEmployment,
  highSkillLabor,
  estimatedOperatingCost,
  operatingWageCost,
  operatingMaterialCost,
  operatingCostCategory,
  isCostLoading,
}: StandardFacilityInfoProps) {
  const { t, i18n } = useTranslation();
  const locale = resolveIntlLocale(i18n.language);
  const masterData = useMasterData();

  /** Shared loading text while fetching, "—" for null, otherwise Money. */
  const renderMoney = (value: number | null) =>
    isCostLoading ? (
      t("common.loading")
    ) : value != null ? (
      <Money value={value} unit />
    ) : (
      "—"
    );

  const ledgerIcon =
    operatingCostCategory != null ? resolveLedgerIcon(operatingCostCategory) : "";

  const highSkillShortage =
    !isCostLoading && highSkillLabor != null ? Math.ceil(highSkillLabor.required - highSkillLabor.spare) : 0;

  return (
    <div className="bc-section">
      <div className="agent-detail-section-title">{t("building_construction.facilityInfo")}</div>
      <div className="bc-info-grid">
        <span className="bc-info-label">{t("building_construction.estimatedMaxProduction")}</span>
        <span className="bc-info-value">
          {isCostLoading
            ? t("common.loading")
            : estimatedMaxProduction != null
            ? Math.round(estimatedMaxProduction).toLocaleString()
            : "—"}
        </span>

        {/* Approximate residents served for infrastructure facilities (null for non-infrastructure facilities). */}
        {!isCostLoading && estimatedServedPopulation != null && (
          <>
            <span
              className="bc-info-label"
              title={t("building_construction.estimatedServedPopulationHelp")}
            >
              {t("building_construction.estimatedServedPopulation")}
            </span>
            <span
              className="bc-info-value"
              title={t("building_construction.estimatedServedPopulationHelp")}
            >
              {t("building_construction.estimatedServedPopulationValue", {
                value: formatApproxPeople(estimatedServedPopulation, locale),
              })}
            </span>
          </>
        )}

        <span className="bc-info-label">{t("building_construction.estimatedEmployment")}</span>
        <span className="bc-info-value">
          {isCostLoading
            ? t("common.loading")
            : estimatedEmployment != null
            ? t("building_construction.unitPeopleValue", { value: Math.round(estimatedEmployment) })
            : "—"}
        </span>

        <span className="bc-info-label">{t("building_construction.estimatedRunningCost")}</span>
        <span className="bc-info-value">{renderMoney(estimatedOperatingCost)}</span>

        {/* Breakdown (labor/material costs). Display only after fetching. */}
        {!isCostLoading && operatingWageCost != null && (
          <>
            <span className="bc-info-label bc-info-label--sub">
              {t("building_construction.runningCostWage")}
            </span>
            <span className="bc-info-value bc-info-value--sub">
              <Money value={operatingWageCost} unit />
            </span>
          </>
        )}
        {!isCostLoading && operatingMaterialCost != null && (
          <>
            <span className="bc-info-label bc-info-label--sub">
              {t("building_construction.runningCostMaterial")}
            </span>
            <span className="bc-info-value bc-info-value--sub">
              <Money value={operatingMaterialCost} unit />
            </span>
          </>
        )}

        {/* Source budget category (operating expense category when built as a public facility). */}
        {!isCostLoading && operatingCostCategory != null && (
          <>
            <span className="bc-info-label">{t("building_construction.runningCostBudget")}</span>
            <span className="bc-info-value bc-ledger-value">
              {ledgerIcon && <img src={ledgerIcon} alt="" className="bc-ledger-icon" />}
              {t(`budget.category.${operatingCostCategory}`)}
            </span>
          </>
        )}
      </div>
      {highSkillShortage > 0 && highSkillLabor != null && (
        <div className="construction-supply-note construction-supply-note-mild">
          {t("building_construction.highSkillShortage", {
            skill: masterData?.skills[highSkillLabor.skill]?.display_name ?? "",
            value: highSkillShortage,
          })}
        </div>
      )}
    </div>
  );
}
