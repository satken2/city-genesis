import { useTranslation } from "react-i18next";
import { STATION_EXITS } from "../../constants";
import "./PathConstructionPanel.css";

/** Exit (none / stairs / station building) at each end of a station building path. */
export function StationExitsSelect({ startExit, endExit, onChangeStart, onChangeEnd }: {
  startExit: string;
  endExit: string;
  onChangeStart: (value: string) => void;
  onChangeEnd: (value: string) => void;
}) {
  const { t } = useTranslation();
  const rows = [
    { label: t("station.startExit"), value: startExit, onChange: onChangeStart },
    { label: t("station.endExit"), value: endExit, onChange: onChangeEnd },
  ];
  return (
    <>
      {rows.map((row) => (
        <label className="pc-settings-row" key={row.label}>
          <span className="pc-settings-label">{row.label}</span>
          <select className="pc-select" value={row.value} onChange={(event) => row.onChange(event.target.value)}>
            {STATION_EXITS.map((exit) => (
              <option key={exit} value={exit}>{t(`station.exit_${exit}`)}</option>
            ))}
          </select>
        </label>
      ))}
    </>
  );
}
