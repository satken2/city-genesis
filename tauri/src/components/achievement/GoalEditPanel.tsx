/**
 * Goal editor (scenario authoring mode only, window_type "goal_edit")
 *
 * One goal script judges every goal and sets their order; titles, completion texts, and rewards are kept per goal name.
 * The core checks the script shortly after each change (POST /goals/script/check), returning either the line at fault or
 * the goals with their values in the open city, so the text fields always follow the script. Saving replaces everything
 * and restarts completion records.
 *
 * The function list is how authors learn the available values and the variant, line, and product numbers; choosing an
 * entry inserts it at the cursor.
 */
import { useEffect, useMemo, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import { emit } from "@tauri-apps/api/event";

import { TYPE_BUILDING, TYPE_STANDARD, TYPE_TRADE } from "../../constants";
import { useMasterData } from "../../contexts/MasterDataContext";
import type { GoalState } from "../../types";
import { buildApiUrl, fetchApi } from "../../utils/api";
import { describeError } from "../../utils/errors";
import { GOALS_CHANGED_EVENT, goalProgressText } from "../../utils/goals";
import { useHintbarText } from "../../utils/hintbar";
import { compactLocalizedText, missingEnglish, resolveIntlLocale, type LocalizedText } from "../../utils/locale";
import { GoalMark } from "../common/GoalList";
import { LocalizedTextFields } from "../common/LocalizedTextFields";
import "./GoalEditPanel.css";

type GoalSettings = { title: LocalizedText; completion_text: LocalizedText; reward: number };
type GoalScript = { script: string; settings: Record<string, GoalSettings> };

const CHECK_DELAY_MS = 400;
const NO_SETTINGS: GoalSettings = { title: {}, completion_text: {}, reward: 0 };
const JSON_HEADERS = { "Content-Type": "application/json" };

/** Goal script functions that read a city value; those with choices take the number of the chosen entry. */
const CITY_FUNCTIONS: { name: string; choices?: "facilities" | "lines" | "products"; numbered?: boolean }[] = [
  { name: "population" },
  { name: "tourists" },
  { name: "living_environment" },
  { name: "noise" },
  { name: "safety" },
  { name: "commute_minutes" },
  { name: "facilities", choices: "facilities" },
  { name: "active", numbered: true },
  { name: "lines", choices: "lines" },
  { name: "exports", choices: "products" },
  { name: "export_amount", choices: "products" },
];
const FACILITY_TYPES = [TYPE_STANDARD, TYPE_TRADE, TYPE_BUILDING];

type Choice = { id: string; label: string };

function choicesOf<T extends { display_name: string }>(entries: Record<number, T> | undefined, locale: string, accepts: (entry: T) => boolean = () => true): Choice[] {
  return Object.entries(entries ?? {})
    .filter(([, entry]) => accepts(entry))
    .map(([id, entry]) => ({ id, label: entry.display_name }))
    .sort((a, b) => a.label.localeCompare(b.label, locale));
}

export function GoalEditPanel({ apiBaseUrl, onClose }: { apiBaseUrl: string; onClose: () => void }) {
  const { t, i18n } = useTranslation();
  useHintbarText(t("hint.goalEdit"));
  const locale = resolveIntlLocale(i18n.language);
  const masterData = useMasterData();
  const scriptRef = useRef<HTMLTextAreaElement | null>(null);

  const [script, setScript] = useState<string | null>(null);
  const [settings, setSettings] = useState<Record<string, GoalSettings>>({});
  /** Result for the last script the core accepted. Kept while a line is half typed so that the text fields stay in place. */
  const [checked, setChecked] = useState<{ script: string; goals: GoalState[] }>({ script: "", goals: [] });
  const [scriptError, setScriptError] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);

  useEffect(() => {
    const controller = new AbortController();
    fetchApi<GoalScript>(buildApiUrl(apiBaseUrl, "/api/v1/goals/script"), { signal: controller.signal })
      .then((saved) => { setScript(saved.script); setSettings(saved.settings); })
      .catch((reason: unknown) => { if (!controller.signal.aborted) setError(describeError(reason)); });
    return () => controller.abort();
  }, [apiBaseUrl]);

  useEffect(() => {
    if (script === null) return;
    const controller = new AbortController();
    const timer = window.setTimeout(() => {
      fetchApi<{ goals: GoalState[] }>(buildApiUrl(apiBaseUrl, "/api/v1/goals/script/check"), {
        method: "POST", headers: JSON_HEADERS, body: JSON.stringify({ script }), signal: controller.signal,
      })
        .then(({ goals }) => { setChecked({ script, goals }); setScriptError(null); })
        .catch((reason: unknown) => { if (!controller.signal.aborted) setScriptError(describeError(reason)); });
    }, CHECK_DELAY_MS);
    return () => { window.clearTimeout(timer); controller.abort(); };
  }, [apiBaseUrl, script]);

  const choices = useMemo(() => ({
    facilities: choicesOf(masterData?.agents, locale, (agent) => FACILITY_TYPES.includes(agent.type)),
    lines: choicesOf(masterData?.transit, locale),
    products: choicesOf(masterData?.products, locale, (product) => product.trade),
  }), [masterData, locale]);

  /** Insert at the cursor and leave the cursor before `caretFromEnd` characters from the end of the inserted text. */
  function insert(text: string, caretFromEnd = 0) {
    const area = scriptRef.current;
    if (!area || script === null) return;
    const caret = area.selectionStart + text.length - caretFromEnd;
    setScript(script.slice(0, area.selectionStart) + text + script.slice(area.selectionEnd));
    requestAnimationFrame(() => { area.focus(); area.setSelectionRange(caret, caret); });
  }

  function update(key: string, change: Partial<GoalSettings>) {
    setSettings((current) => ({ ...current, [key]: { ...(current[key] ?? NO_SETTINGS), ...change } }));
  }

  const settingsOf = (key: string) => settings[key] ?? NO_SETTINGS;
  const textsMissing = checked.goals.some(({ key }) =>
    missingEnglish(settingsOf(key).title, true) || missingEnglish(settingsOf(key).completion_text, false));
  const canSave = !saving && scriptError === null && checked.script === script && !textsMissing;

  async function save(script: string) {
    setSaving(true);
    setError(null);
    try {
      await fetchApi(buildApiUrl(apiBaseUrl, "/api/v1/goals/script"), {
        method: "PUT",
        headers: JSON_HEADERS,
        body: JSON.stringify({
          script,
          settings: Object.fromEntries(checked.goals.map(({ key }) => [key, {
            title: compactLocalizedText(settingsOf(key).title),
            completion_text: compactLocalizedText(settingsOf(key).completion_text),
            reward: settingsOf(key).reward,
          }])),
        } satisfies GoalScript),
      });
      await emit(GOALS_CHANGED_EVENT);
      onClose();
    } catch (reason) {
      setError(describeError(reason));
      setSaving(false);
    }
  }

  if (script === null) {
    return <p className="goal-edit__loading">{error ?? t("common.loading")}</p>;
  }

  return (
    <div className="goal-edit">
      <div className="goal-edit__columns">
        <section className="goal-edit__column">
          <h3 className="agent-detail-section-title">{t("goalEdit.script")}</h3>
          <p className="goal-edit__hint">{t("goalEdit.scriptHint")}</p>
          <textarea ref={scriptRef} className="goal-edit__script" dir="ltr" spellCheck={false} rows={12} maxLength={20000}
            aria-label={t("goalEdit.script")} value={script} onChange={(e) => setScript(e.target.value)} />
          {scriptError && <p className="goal-edit__error" role="alert">{scriptError}</p>}

          <h3 className="agent-detail-section-title">{t("goalEdit.functions")}</h3>
          <dl className="goal-edit__functions">
            <dt>
              <button type="button" className="goal-edit__function" dir="ltr" onClick={() => insert('goal("", )', 4)}>goal()</button>
            </dt>
            <dd>{t("goalEdit.function.goal")}</dd>
            {CITY_FUNCTIONS.map(({ name, choices: kind, numbered }) => [
              <dt key={name}>
                {kind ? (
                  <select className="goal-edit__function" dir="ltr" value="" aria-label={`${name}()`} onChange={(e) => insert(`${name}(${e.target.value})`)}>
                    <option value="">{name}()</option>
                    {choices[kind].map(({ id, label }) => <option key={id} value={id}>{label} ({id})</option>)}
                  </select>
                ) : (
                  <button type="button" className="goal-edit__function" dir="ltr" onClick={() => insert(`${name}()`, numbered ? 1 : 0)}>{name}()</button>
                )}
              </dt>,
              <dd key={`${name}-description`}>{t(`goalEdit.function.${name}`)}</dd>,
            ])}
          </dl>
        </section>

        <section className="goal-edit__column">
          <h3 className="agent-detail-section-title">{t("achievements.title")}</h3>
          {checked.goals.length === 0 ? <p className="goal-edit__hint">{t("achievements.noGoals")}</p> : <>
            <table className="goal-edit__goals">
              <thead>
                <tr><th colSpan={3} /><th>{t("goalComplete.reward")}</th></tr>
              </thead>
              <tbody>
                {checked.goals.map((goal) => (
                  <tr key={goal.key}>
                    <td><GoalMark completed={goal.completed} /></td>
                    <td className="goal-edit__key" dir="ltr">{goal.key}</td>
                    <td className="goal-edit__progress">{goalProgressText({ ...goal, keep: true }, locale)}</td>
                    <td>
                      <input type="number" className="goal-edit__reward" min={0} max={1e15} step={1} aria-label={`${goal.key}: ${t("goalComplete.reward")}`}
                        value={settingsOf(goal.key).reward}
                        onChange={(e) => update(goal.key, { reward: Math.min(1e15, Math.max(0, Math.floor(Number(e.target.value) || 0))) })} />
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
            <LocalizedTextFields
              disabled={saving}
              fields={checked.goals.flatMap(({ key }) => [
                { key: `${key}.title`, label: `${key}: ${t("goalEdit.title")}`, maxLength: 200 },
                { key: `${key}.completion_text`, label: `${key}: ${t("goalEdit.completionText")}`, maxLength: 2000, multiline: true },
              ])}
              value={Object.fromEntries(checked.goals.flatMap(({ key }) => [
                [`${key}.title`, settingsOf(key).title], [`${key}.completion_text`, settingsOf(key).completion_text],
              ]))}
              onChange={(texts) => checked.goals.forEach(({ key }) =>
                update(key, { title: texts[`${key}.title`] ?? {}, completion_text: texts[`${key}.completion_text`] ?? {} }))}
            />
            {textsMissing && <p className="goal-edit__hint">{t("goalEdit.englishRequired")}</p>}
          </>}
        </section>
      </div>

      <footer className="goal-edit__footer">
        {error && <p className="goal-edit__error" role="alert">{error}</p>}
        <button type="button" className="goal-edit__save" disabled={!canSave} onClick={() => void save(script)}>
          {t(saving ? "goalEdit.saving" : "common.save")}
        </button>
      </footer>
    </div>
  );
}
