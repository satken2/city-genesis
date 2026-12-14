import { useTranslation } from "react-i18next";
import { PASSAGE_MODES } from "../../constants";
import "./PathConstructionPanel.css";

/** Passage mode of a saved station building, changed from its detail panel (new paths get it from the core). */
export function StationPassageModeSelect({ value, onChange, disabled = false }: {
  value: string;
  onChange: (value: string) => void;
  disabled?: boolean;
}) {
  const { t } = useTranslation();
  return (
      <label className="pc-settings-row">
        <span className="pc-settings-label">{t("station.passageMode")}</span>
        <select className="pc-select" value={value} onChange={(event) => onChange(event.target.value)} disabled={disabled}>
          {PASSAGE_MODES.map((mode) => (
            <option key={mode} value={mode}>{t(`station.passageMode_${mode}`)}</option>
          ))}
        </select>
      </label>
  );
}
