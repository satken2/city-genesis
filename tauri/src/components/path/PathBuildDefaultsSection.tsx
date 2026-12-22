/**
 * Equipment and appearance of paths about to be placed.
 *
 * These are the city's defaults for the variant, saved with the city as soon as they change. The core gives them to every new
 * path of the variant, including roads from bulk creation and automatic expansion, so the creation request does not carry them.
 * Unity's placement preview shows neither; they appear once the path is confirmed.
 */

import { useEffect, useState } from "react";
import { useTranslation } from "react-i18next";
import { useMasterData } from "../../contexts/MasterDataContext";
import { PATH_APPEARANCE_STANDARD } from "../../constants";
import type { PathData } from "../../types";
import { buildApiUrl, fetchApi } from "../../utils/api";
import { describeError } from "../../utils/errors";
import { PathAppearanceSelect, usePathAppearances } from "./PathAppearanceRow";
import { PathEquipmentRows, pathEquipmentTitleKey, visibleEquipmentFields, type PathEquipment } from "./PathEquipmentPanel";

import "../agent/AgentDetailPanel.css";
import "./PathDetailPanel.css";

type BuildDefaults = PathEquipment & Pick<PathData, "appearance">;

export function PathBuildDefaultsSection({ apiBaseUrl, variant, disabled }: {
  apiBaseUrl: string; variant: number; disabled: boolean;
}) {
  const { t } = useTranslation();
  const master = useMasterData()?.paths[variant];
  const appearances = usePathAppearances("path_build", variant);
  const [defaults, setDefaults] = useState<BuildDefaults | null>(null);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const url = buildApiUrl(apiBaseUrl, "/api/v1/paths/build-defaults/{id}", String(variant));

  useEffect(() => {
    const controller = new AbortController();
    fetchApi<BuildDefaults>(url, { signal: controller.signal })
      .then(setDefaults)
      .catch(e => { if (!controller.signal.aborted) setError(describeError(e)); });
    return () => controller.abort();
  }, [url]);

  async function save(change: Partial<BuildDefaults>) {
    setSaving(true); setError(null);
    try {
      setDefaults(await fetchApi<BuildDefaults>(url, {
        method: "PATCH", headers: { "Content-Type": "application/json" }, body: JSON.stringify(change),
      }));
    } catch (e) { setError(describeError(e)); }
    finally { setSaving(false); }
  }

  const fields = defaults ? visibleEquipmentFields(master, defaults) : [];
  const showAppearance = defaults !== null && (appearances.length > 0 || defaults.appearance !== PATH_APPEARANCE_STANDARD);
  if (!fields.length && !showAppearance && !error) return null;
  return (
    <div className="pc-section">
      <div className="agent-detail-section-title">{t(fields.length ? pathEquipmentTitleKey(master) : "path.appearance")}</div>
      <div className="agent-detail-grid">
        {defaults && <PathEquipmentRows fields={fields} master={master} values={defaults} disabled={disabled || saving}
          onChange={(field, value) => void save({ [field]: value })} />}
        {showAppearance && <>
          <label className="agent-detail-label" htmlFor="path-appearance">{t("path.appearance")}</label>
          <span className="agent-detail-value">
            <PathAppearanceSelect value={defaults.appearance} appearances={appearances} disabled={disabled || saving}
              onChange={appearance => void save({ appearance })} />
          </span>
        </>}
      </div>
      {error && <span className="zone-change-error" role="alert">{error}</span>}
    </div>
  );
}
