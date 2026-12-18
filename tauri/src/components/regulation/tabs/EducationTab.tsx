/**
 * Education tab
 *
 * School graduation age: children older than this age leave school. Shows the school capacity the city needs at
 * the selected age, read from the per-age counts in the regulations response, so moving the slider does not query
 * the backend.
 */

import { useTranslation } from "react-i18next";
import { SCHOOL_GRADUATION_AGE_MAX, SCHOOL_GRADUATION_AGE_MIN } from "../../../constants";
import { resolveIntlLocale } from "../../../utils/locale";
import { RegulationSection } from "../RegulationForm";

export function EducationTab({
  graduationAge,
  seatsNeeded,
  onGraduationAgeChange,
}: {
  /** Graduation age, preferring the draft */
  graduationAge: number;
  /** Graduation age (string) → residents from the school entry age up to that age */
  seatsNeeded: Record<string, number>;
  onGraduationAgeChange: (age: number) => void;
}) {
  const { t, i18n } = useTranslation();
  const seats = (seatsNeeded[String(graduationAge)] ?? 0).toLocaleString(resolveIntlLocale(i18n.language));

  return (
    <RegulationSection title={t("regulation.schoolTitle")} description={t("regulation.schoolGraduationDescription")}>
      <div className="regulation-building-row">
        <label htmlFor="school-graduation-age">{t("regulation.schoolGraduationAge")}</label>
        <input id="school-graduation-age" type="range" min={SCHOOL_GRADUATION_AGE_MIN} max={SCHOOL_GRADUATION_AGE_MAX}
          step={1} value={graduationAge} onChange={e => onGraduationAgeChange(Number(e.target.value))} />
        <output htmlFor="school-graduation-age">{t("regulation.schoolGraduationAgeValue", { age: graduationAge })}</output>
      </div>
      <div className="regulation-building-row">
        <span>{t("regulation.schoolSeatsNeeded")}</span>
        <output>{t("regulation.schoolSeatsNeededValue", { seats })}</output>
      </div>
    </RegulationSection>
  );
}
