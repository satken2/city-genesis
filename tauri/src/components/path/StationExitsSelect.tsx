import { useTranslation } from "react-i18next";
import { STATION_EXIT_HOUSE, STATION_EXITS } from "../../constants";
import "./PathConstructionPanel.css";

/** Exit (none / stairs / station building) at each end of a station building path. Stairs-only variants offer no building. */
export function StationExitsSelect({ startExit, endExit, houseAllowed, onChangeStart, onChangeEnd }: {
  startExit: string;
  endExit: string;
  houseAllowed: boolean;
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
            {STATION_EXITS.filter((exit) => houseAllowed || exit !== STATION_EXIT_HOUSE).map((exit) => (
              <option key={exit} value={exit}>{t(`station.exit_${exit}`)}</option>
            ))}
          </select>
        </label>
      ))}
    </>
  );
}
