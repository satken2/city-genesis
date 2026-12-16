/**
 * Immigration policy tab
 *
 * Admission: whether to accept immigrants at all, the admission quota, and the unemployment rate that stops new applicants.
 * Household conditions and skill requirements: reject applicant immigrant households that do not meet them.
 *
 * Drafts use separate state from building regulations because fields include bool/dict types.
 */

import { useCallback, useMemo } from "react";
import { useTranslation } from "react-i18next";
import { useMasterData } from "../../../contexts/MasterDataContext";
import type { SkillEntry } from "../../../types";
import type { ImmigrationRegulations } from "../regulationTypes";
import { RegulationSection } from "../RegulationForm";

/** Scalar (nondictionary) keys used for save payloads and change detection */
export const IMMIGRATION_SCALAR_KEYS = [
  "immigration_enabled",
  "immigration_age_min",
  "immigration_age_max",
  "immigration_allow_single",
  "immigration_allow_married_no_children",
  "immigration_allow_with_children",
  "immigration_gender_policy",
  "immigration_quota",
  "immigration_max_unemployment_rate",
] as const;

/** Numeric input fields */
type ImmNumberKey =
  | "immigration_age_min"
  | "immigration_age_max"
  | "immigration_gender_policy"
  | "immigration_quota"
  | "immigration_max_unemployment_rate";

/** Checkbox fields (allowed household compositions) */
type ImmBoolKey =
  | "immigration_enabled"
  | "immigration_allow_single"
  | "immigration_allow_married_no_children"
  | "immigration_allow_with_children";

/** Household composition checkbox order */
const HOUSEHOLD_CHECKS: { key: ImmBoolKey; labelKey: string }[] = [
  { key: "immigration_allow_single", labelKey: "regulation.immigrationAllowSingle" },
  { key: "immigration_allow_married_no_children", labelKey: "regulation.immigrationAllowMarriedNoChildren" },
  { key: "immigration_allow_with_children", labelKey: "regulation.immigrationAllowWithChildren" },
];

export function ImmigrationTab({
  cityImmigration,
  pendingImmigration,
  skillSliderMax,
  onNumberChange,
  onBoolChange,
  onSkillThresholdChange,
}: {
  /** Saved values retrieved from the API */
  cityImmigration: ImmigrationRegulations;
  /** Draft values; absent keys display saved values. */
  pendingImmigration: Partial<ImmigrationRegulations>;
  /** Skill requirement slider maximum: the city's HIGH_SKILL_BOUNDARY, the top citizen skills reach through higher education. */
  skillSliderMax: number;
  onNumberChange: (key: ImmNumberKey, value: number) => void;
  onBoolChange: (key: ImmBoolKey, value: boolean) => void;
  onSkillThresholdChange: (skillId: number, value: number) => void;
}) {
  const { t } = useTranslation();
  const masterData = useMasterData();

  /** All skills in ID order for rendering skill requirement sliders */
  const skillEntries = useMemo(() => {
    if (!masterData?.skills) return [];
    return Object.entries(masterData.skills)
      .map(([id, entry]) => ({
        id: Number(id),
        display_name: (entry as SkillEntry).display_name,
      }))
      .sort((a, b) => a.id - b.id);
  }, [masterData?.skills]);

  /** Displayed scalar value, preferring the draft */
  const getScalar = useCallback(
    <K extends keyof ImmigrationRegulations>(key: K): ImmigrationRegulations[K] =>
      (pendingImmigration[key] ?? cityImmigration[key]) as ImmigrationRegulations[K],
    [pendingImmigration, cityImmigration],
  );

  /** Whether a scalar field differs from its saved value */
  const isModified = useCallback(
    (key: keyof ImmigrationRegulations): boolean => getScalar(key) !== cityImmigration[key],
    [getScalar, cityImmigration],
  );

  /** Required threshold for the specified skill (current slider position); defaults to 0. */
  const getSkillThreshold = useCallback(
    (skillId: number): number => {
      const key = String(skillId);
      const pending = pendingImmigration.immigration_skill_thresholds;
      if (pending && key in pending) return pending[key];
      return cityImmigration.immigration_skill_thresholds[key] ?? 0;
    },
    [pendingImmigration, cityImmigration],
  );

  /** Shared numeric input handler. Ignore negative or nonnumeric input and retain the previous value. */
  const handleNumberChange = useCallback(
    (key: ImmNumberKey, rawValue: string) => {
      const parsed = parseInt(rawValue, 10);
      if (isNaN(parsed) || parsed < 0) return;
      onNumberChange(key, parsed);
    },
    [onNumberChange],
  );

  /** The API exchanges the stopping unemployment rate as a 0–1 ratio; the UI edits whole percentages. */
  const handleUnemploymentLimitChange = useCallback(
    (rawValue: string) => {
      const parsed = parseInt(rawValue, 10);
      if (isNaN(parsed) || parsed < 0 || parsed > 100) return;
      onNumberChange("immigration_max_unemployment_rate", parsed / 100);
    },
    [onNumberChange],
  );

  return (
    <>
      <RegulationSection title={t("regulation.immigrationAdmissionTitle")}>
        <div className="regulation-immigration-list">
          <div className="regulation-immigration-row regulation-immigration-row--check">
            <label className="regulation-immigration-checkbox">
              <input
                type="checkbox"
                checked={getScalar("immigration_enabled")}
                onChange={(e) => onBoolChange("immigration_enabled", e.target.checked)}
              />
              <span className={isModified("immigration_enabled") ? "regulation-immigration-checkbox--modified" : ""}>
                {t("regulation.immigrationEnabled")}
              </span>
            </label>
          </div>

          {/* Admission limit (quota) */}
          <div className="regulation-immigration-row">
            <span
              className={[
                "regulation-immigration-row__name",
                isModified("immigration_quota") && "regulation-immigration-row__name--modified",
              ]
                .filter(Boolean)
                .join(" ")}
            >
              {t("regulation.immigrationQuota")}
            </span>
            <div className="regulation-immigration-row__input-group">
              <input
                type="number"
                min={0}
                step={1}
                className={[
                  "regulation-immigration-input",
                  isModified("immigration_quota") && "regulation-immigration-input--modified",
                ]
                  .filter(Boolean)
                  .join(" ")}
                value={getScalar("immigration_quota")}
                onChange={(e) => handleNumberChange("immigration_quota", e.target.value)}
              />
              <span className="regulation-immigration-separator">
                {t("regulation.immigrationQuotaUnit")}
              </span>
            </div>
          </div>
          <p className="regulation-immigration-quota-hint">
            {t("regulation.immigrationQuotaHint")}
          </p>

          <div className="regulation-immigration-row">
            <span
              className={[
                "regulation-immigration-row__name",
                isModified("immigration_max_unemployment_rate") && "regulation-immigration-row__name--modified",
              ]
                .filter(Boolean)
                .join(" ")}
            >
              {t("regulation.immigrationMaxUnemployment")}
            </span>
            <div className="regulation-immigration-row__input-group">
              <input
                type="number"
                min={0}
                max={100}
                step={1}
                className={[
                  "regulation-immigration-input",
                  isModified("immigration_max_unemployment_rate") && "regulation-immigration-input--modified",
                ]
                  .filter(Boolean)
                  .join(" ")}
                value={Math.round(getScalar("immigration_max_unemployment_rate") * 100)}
                onChange={(e) => handleUnemploymentLimitChange(e.target.value)}
              />
              <span className="regulation-immigration-separator">%</span>
            </div>
          </div>
          <p className="regulation-immigration-quota-hint">
            {t("regulation.immigrationMaxUnemploymentHint")}
          </p>
        </div>
      </RegulationSection>

      <RegulationSection title={t("regulation.immigrationHouseholdTitle")}>
        <div className="regulation-immigration-list">
          {/* Household head age range */}
          <div className="regulation-immigration-row">
            <span
              className={[
                "regulation-immigration-row__name",
                (isModified("immigration_age_min") || isModified("immigration_age_max")) &&
                  "regulation-immigration-row__name--modified",
              ]
                .filter(Boolean)
                .join(" ")}
            >
              {t("regulation.immigrationAgeRange")}
            </span>
            <div className="regulation-immigration-row__input-group">
              <input
                type="number"
                min={0}
                max={120}
                step={1}
                className={[
                  "regulation-immigration-input",
                  isModified("immigration_age_min") && "regulation-immigration-input--modified",
                ]
                  .filter(Boolean)
                  .join(" ")}
                value={getScalar("immigration_age_min")}
                onChange={(e) => handleNumberChange("immigration_age_min", e.target.value)}
              />
              <span className="regulation-immigration-separator">〜</span>
              <input
                type="number"
                min={0}
                max={120}
                step={1}
                className={[
                  "regulation-immigration-input",
                  isModified("immigration_age_max") && "regulation-immigration-input--modified",
                ]
                  .filter(Boolean)
                  .join(" ")}
                value={getScalar("immigration_age_max")}
                onChange={(e) => handleNumberChange("immigration_age_max", e.target.value)}
              />
            </div>
          </div>

          {/* Household composition */}
          <div className="regulation-immigration-row regulation-immigration-row--check">
            <span className="regulation-immigration-row__name">
              {t("regulation.immigrationHouseholdComposition")}
            </span>
            <div className="regulation-immigration-checkboxes">
              {HOUSEHOLD_CHECKS.map((check) => (
                <label key={check.key} className="regulation-immigration-checkbox">
                  <input
                    type="checkbox"
                    checked={getScalar(check.key)}
                    onChange={(e) => onBoolChange(check.key, e.target.checked)}
                  />
                  <span className={isModified(check.key) ? "regulation-immigration-checkbox--modified" : ""}>
                    {t(check.labelKey)}
                  </span>
                </label>
              ))}
            </div>
          </div>

          {/* Gender (household head) */}
          <div className="regulation-immigration-row">
            <span
              className={[
                "regulation-immigration-row__name",
                isModified("immigration_gender_policy") && "regulation-immigration-row__name--modified",
              ]
                .filter(Boolean)
                .join(" ")}
            >
              {t("regulation.immigrationGenderPolicy")}
            </span>
            <select
              className="regulation-immigration-select"
              value={getScalar("immigration_gender_policy")}
              onChange={(e) => handleNumberChange("immigration_gender_policy", e.target.value)}
            >
              <option value={0}>{t("regulation.immigrationGenderAny")}</option>
              <option value={1}>{t("regulation.immigrationGenderMale")}</option>
              <option value={2}>{t("regulation.immigrationGenderFemale")}</option>
            </select>
          </div>
        </div>
      </RegulationSection>

      {/* Skill requirements (OR condition) */}
      <RegulationSection
        title={t("regulation.immigrationSkillThresholds")}
        description={t("regulation.immigrationSkillHint")}
      >
        <div className="regulation-skill-list">
          {skillEntries.map((skill) => {
            const value = getSkillThreshold(skill.id);
            const modified = value !== (cityImmigration.immigration_skill_thresholds[String(skill.id)] ?? 0);
            return (
              <div key={skill.id} className="regulation-skill-row">
                <span
                  className={[
                    "regulation-skill-row__name",
                    modified && "regulation-skill-row__name--modified",
                  ]
                    .filter(Boolean)
                    .join(" ")}
                  title={skill.display_name}
                >
                  {skill.display_name}
                </span>
                <div className="regulation-skill-row__control">
                  <input
                    type="range"
                    min={0}
                    max={skillSliderMax}
                    step={0.05}
                    className="regulation-skill-slider"
                    value={value}
                    onChange={(e) => onSkillThresholdChange(skill.id, parseFloat(e.target.value))}
                  />
                  <span className="regulation-skill-value">{value.toFixed(2)}</span>
                </div>
              </div>
            );
          })}
        </div>
      </RegulationSection>
    </>
  );
}
