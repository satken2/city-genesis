import { describeError } from "../../utils/errors";
import { useEffect, useState } from "react";
import { useTranslation } from "react-i18next";
import { listen } from "@tauri-apps/api/event";
import type { PathData } from "../../types";
import { buildApiUrl, fetchApi } from "../../utils/api";
import { IPC_EVENT_PATH_APPEARANCES, queryPathAppearances, sendSessionReload, type PathAppearances } from "../../utils/ipc";
import { PATH_APPEARANCE_STANDARD } from "../../constants";
import appearanceNames from "../../data/pathAppearances.json";

import "./PathDetailPanel.css";

/** An appearance to choose, with its key under `path.appearanceNames`. Models of an asset pack have no name. */
export type PathAppearanceOption = { number: number; name?: string };

const NAMES: Record<string, Record<string, string>> = appearanceNames;

/**
 * Appearances the variant has in the open city (asked from Unity, which alone knows the models).
 * Empty until Unity replies, and stays empty when Unity is not connected.
 */
export function usePathAppearances(windowType: string, variant: number | undefined): PathAppearanceOption[] {
  const [appearances, setAppearances] = useState<PathAppearanceOption[]>([]);
  useEffect(() => {
    setAppearances([]);
    if (variant === undefined) return;
    let disposed = false;
    const unlisten = listen<PathAppearances>(IPC_EVENT_PATH_APPEARANCES, event => {
      if (disposed || event.payload.variant !== variant) return;
      const names = event.payload.bundled ? NAMES[variant] : undefined;
      setAppearances(event.payload.appearances.map(number => ({ number, name: names?.[number] })));
    });
    void unlisten.then(() => disposed ? undefined : queryPathAppearances(windowType, variant)).catch(() => undefined);
    return () => { disposed = true; void unlisten.then(off => off()); };
  }, [windowType, variant]);
  return appearances;
}

/**
 * Select listing the standard appearance and the variant's appearances. A number the open city's models lack (another
 * pack, or a rebuilt variant) stays selectable so the player can see and change it; Unity draws it as standard.
 */
export function PathAppearanceSelect({ value, appearances, disabled, onChange }: {
  value: number; appearances: PathAppearanceOption[]; disabled: boolean; onChange: (appearance: number) => void;
}) {
  const { t } = useTranslation();
  const names = new Map(appearances.map(({ number, name }) => [number, name]));
  const label = (number: number) => {
    if (number === PATH_APPEARANCE_STANDARD) return t("path.appearanceStandard");
    const name = names.get(number);
    return name ? t(`path.appearanceNames.${name}`) : t("path.appearanceNumber", { number });
  };
  const options = [...new Set([PATH_APPEARANCE_STANDARD, ...names.keys(), value])].sort((a, b) => a - b);
  return <select id="path-appearance" className="zone-change-select" value={value} disabled={disabled}
    onChange={e => onChange(Number(e.target.value))}>
    {options.map(number => <option key={number} value={number}>{label(number)}</option>)}
  </select>;
}

/**
 * Appearance row of the path detail basic information grid (label + value cells).
 * The choice is saved immediately, and Unity redraws the path.
 */
export function PathAppearanceRow({ path, appearances, apiBaseUrl, onSaved, disabled = false }: {
  path: PathData; appearances: PathAppearanceOption[]; apiBaseUrl: string; onSaved: (path: PathData) => void; disabled?: boolean;
}) {
  const { t } = useTranslation();
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  useEffect(() => setError(null), [path.path_id]);

  async function save(appearance: number) {
    if (disabled) return;
    setSaving(true); setError(null);
    try {
      const updated = await fetchApi<PathData>(buildApiUrl(apiBaseUrl, "/api/v1/paths/{id}", String(path.path_id)), {
        method: "PATCH", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ appearance }),
      });
      onSaved(updated);
      await sendSessionReload();
    } catch (e) { setError(describeError(e)); }
    finally { setSaving(false); }
  }

  return <>
    <label className="agent-detail-label" htmlFor="path-appearance">{t("path.appearance")}</label>
    <span className="agent-detail-value">
      <PathAppearanceSelect value={path.appearance} appearances={appearances} disabled={disabled || saving}
        onChange={appearance => void save(appearance)} />
      {error && <span className="zone-change-error" role="alert">{error}</span>}
    </span>
  </>;
}
