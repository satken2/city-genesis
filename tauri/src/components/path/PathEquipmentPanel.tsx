import { describeError } from "../../utils/errors";
import { Fragment, useEffect, useState } from "react";
import { useTranslation } from "react-i18next";
import { useMasterData } from "../../contexts/MasterDataContext";
import type { PathData, PathMasterEntry } from "../../types";
import { fetchApi, buildApiUrl } from "../../utils/api";
import { sendSessionReload } from "../../utils/ipc";
import {
  PATH_EQUIPMENT_FIELDS,
  PATH_EQUIPMENT_NONE,
  PATH_EQUIPMENT_STANDARD,
  PATH_SHELTER_FULL,
  PATH_SHELTER_SIMPLE,
  PATH_UTILITY_OVERHEAD,
  PATH_UTILITY_UNDERGROUND,
} from "../../constants";

import "./PathDetailPanel.css";
import "./PathTrafficPanel.css";

type AllowedField<K> = K extends `${infer Field}_allowed` ? Field : never;
/** Equipment fields: the PathData keys whose variant master has a `<field>_allowed` flag (the PATH_EQUIPMENT_FIELDS set). */
type EquipmentField = keyof PathData & AllowedField<keyof PathMasterEntry>;
export const pathEquipmentFields = PATH_EQUIPMENT_FIELDS as EquipmentField[];
export type PathEquipment = Pick<PathData, EquipmentField>;
const selection = (path: PathData) =>
  Object.fromEntries(pathEquipmentFields.map(field => [field, path[field]])) as PathEquipment;

type Choice = readonly [value: number, labelKey: string];
const STANDARD_CHOICES: readonly Choice[] = [[PATH_EQUIPMENT_STANDARD, "pathEquipment.standard"]];
/** Types offered besides "none" when the variant allows the field. Fields not listed offer only the standard type. */
const FIELD_CHOICES: Partial<Record<EquipmentField, readonly Choice[]>> = {
  utility_mode: [[PATH_UTILITY_OVERHEAD, "pathEquipment.overhead"], [PATH_UTILITY_UNDERGROUND, "pathEquipment.underground"]],
  shelter_type: [[PATH_SHELTER_SIMPLE, "pathEquipment.simple"], [PATH_SHELTER_FULL, "pathEquipment.full"]],
};

/** Fields to show: those the variant allows, plus disallowed ones still set so the player can remove them. */
export const visibleEquipmentFields = (master: PathMasterEntry | undefined, values: PathEquipment) =>
  pathEquipmentFields.filter(field => master?.[`${field}_allowed`] || values[field] !== PATH_EQUIPMENT_NONE);

/** Label and select for each equipment field, as cells of an agent-detail-grid. */
export function PathEquipmentRows({ fields, master, values, disabled, onChange }: {
  fields: EquipmentField[]; master: PathMasterEntry | undefined; values: PathEquipment; disabled: boolean;
  onChange: (field: EquipmentField, value: number) => void;
}) {
  const { t } = useTranslation();
  return <>
    {fields.map(field => <Fragment key={field}>
      <label className="agent-detail-label" htmlFor={`path-equipment-${field}`}>{t(`pathEquipment.${field}`)}</label>
      <div className="agent-detail-value">
        <select id={`path-equipment-${field}`} className="zone-change-select" value={values[field]} disabled={disabled} onChange={e => onChange(field, Number(e.target.value))}>
          <option value={PATH_EQUIPMENT_NONE}>{t("pathEquipment.none")}</option>
          {master?.[`${field}_allowed`] && (FIELD_CHOICES[field] ?? STANDARD_CHOICES).map(([value, labelKey]) =>
            <option key={value} value={value}>{t(labelKey)}</option>)}
        </select>
      </div>
    </Fragment>)}
  </>;
}

/** Title of the equipment section and tab: platform equipment for variants with a platform, road equipment otherwise. */
export const pathEquipmentTitleKey = (master: PathMasterEntry | undefined) =>
  (master?.platform_width ?? 0) > 0 ? "pathEquipment.platformTitle" : "pathEquipment.title";

export function PathEquipmentPanel({ path, apiBaseUrl, onSaved, disabled = false }: {
  path: PathData; apiBaseUrl: string; onSaved: (path: PathData) => void; disabled?: boolean;
}) {
  const { t } = useTranslation();
  const master = useMasterData()?.paths[path.path_variant];
  const [draft, setDraft] = useState<PathEquipment>(() => selection(path));
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  useEffect(() => { setDraft(selection(path)); setError(null); }, [path]);
  const available = visibleEquipmentFields(master, path);
  if (!available.length) return null;
  const dirty = pathEquipmentFields.some(field => draft[field] !== path[field]);
  async function save() {
    if (disabled) return;
    setSaving(true); setError(null);
    try {
      const updated = await fetchApi<PathData>(buildApiUrl(apiBaseUrl, "/api/v1/paths/{id}", String(path.path_id)), {
        method: "PATCH", headers: { "Content-Type": "application/json" }, body: JSON.stringify(draft),
      });
      onSaved(updated);
      await sendSessionReload();
    } catch (e) { setError(describeError(e)); }
    finally { setSaving(false); }
  }
  return <section className="agent-detail-section path-equipment-section">
    <h3 className="agent-detail-section-title">{t(pathEquipmentTitleKey(master))}</h3>
    <div className="agent-detail-grid">
      <PathEquipmentRows fields={available} master={master} values={draft} disabled={disabled || saving}
        onChange={(field, value) => setDraft(prev => ({ ...prev, [field]: value }))} />
    </div>
    <div className="path-save-row">
      {error && <span className="path-save-error" role="alert">{error}</span>}
      <button className="path-save-btn" type="button" disabled={disabled || saving || !dirty} onClick={() => void save()}>{t("pathEquipment.apply")}</button>
    </div>
  </section>;
}
