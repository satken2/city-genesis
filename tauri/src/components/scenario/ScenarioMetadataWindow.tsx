/**
 * Scenario introduction window. Opened by Save as Scenario / Save as Another Scenario in the system menu
 * (creation mode), or Edit Introduction in scenario management.
 *
 * - Enter multilingual title, description, completion conditions, and initial city name. English is always
 *   required for the title, and required for other fields if any language has text. Fall back to English when
 *   the display language is missing.
 * - Credits are a single untranslated text, since data providers prescribe their attribution wording. They belong
 *   to the city, so creation mode starts from the current city's credits and derived scenarios keep them.
 * - Set starting options (play mode, simulation days, ground cover) and whether players may change them at game
 *   start. UI checkboxes mean Editable; invert them into fixed fields (scenario_fixed_options) for the core.
 *   Construction skipping and free supply have no value here (a scenario never chooses them); the author only
 *   decides whether players may choose them.
 *   Also select a default asset pack; like language, players may always change it, so it cannot be fixed.
 * - Show the city's naming language first in starting options. It cannot be edited here: changing language
 *   without renaming would break name-regeneration decisions at game start. Players may always change it, so
 *   Editable stays checked and cannot be cleared.
 * - Select achievements that cannot be unlocked in cities started from this scenario
 *   (scenario_disabled_achievements). Checked achievements are disabled.
 * - Creation mode (create) starts from the current city's introduction/options. Save creates a new scenario
 *   without overwriting existing ones. Nothing is written before saving, so cancellation leaves nothing behind.
 *   Before creation, stage the chosen image with the core for the next save; if none was chosen, capture the 3D
 *   view immediately before saving.
 */
import { useEffect, useState } from "react";
import { emit } from "@tauri-apps/api/event";
import { useTranslation } from "react-i18next";
import { buildApiUrl, fetchApi } from "../../utils/api";
import { AssetPackEntry, ScenarioEntry, ScenarioStartOption, captureSaveThumbnail, fetchAssetPacks, saveError, uploadScenarioThumbnail } from "../../utils/saves";
import { compactLocalizedText, missingEnglish, resolveLocalizedText, type LocalizedText } from "../../utils/locale";
import { ACHIEVEMENT_IDS, ASSET_PACK_STANDARD, CITY_PLAY_MODES, GROUND_COVER_TYPES, PLAY_MODE_NORMAL, SIMULATION_DAYS_CHOICES } from "../../constants";
import { normalizeGroundCover } from "../terrain/terrainData";
import { LocalizedTextFields } from "../common/LocalizedTextFields";
import { ScenarioThumbnail } from "../common/ScenarioThumbnail";
import { SaveVersionInfo } from "../common/SaveVersionInfo";
import "./Scenarios.css";

type Texts = Record<string, LocalizedText | undefined>;
/** Start settings whose value is chosen from a list here. */
type ValueOption = Extract<ScenarioStartOption, "play_mode" | "simulation_days" | "ground_cover">;
type Options = Record<ValueOption, number>;

const TEXT_KEYS = ["scenario_title", "scenario_description", "scenario_city_name"] as const;
const START_OPTIONS: ValueOption[] = ["play_mode", "simulation_days", "ground_cover"];
const ASSIST_OPTIONS: ScenarioStartOption[] = ["skip_construction", "free_supply"];

/** Initial form data: saved scenario when editing; current city (GET /api/v1/city/) and city language when creating. */
type ScenarioSource = Pick<ScenarioEntry, (typeof TEXT_KEYS)[number] | "scenario_fixed_options" | "scenario_disabled_achievements"
  | "author" | "language" | "scenario_credits" | "play_mode" | "simulation_days" | "ground_cover" | "asset_pack">;

function startOptionsOf(source: ScenarioSource): Options {
  return {
    play_mode: source.play_mode ?? PLAY_MODE_NORMAL,
    simulation_days: source.simulation_days || 30,
    ground_cover: normalizeGroundCover(source.ground_cover),
  };
}

export function ScenarioMetadataWindow({ apiBaseUrl, scenarioId, create = false, onClose }: {
  apiBaseUrl: string; scenarioId: string; create?: boolean; onClose: () => void;
}) {
  const { t, i18n } = useTranslation();
  const [entry, setEntry] = useState<ScenarioEntry | null>(null);
  const [language, setLanguage] = useState<string | null>(null);
  const [texts, setTexts] = useState<Texts>({});
  const [author, setAuthor] = useState("");
  const [credits, setCredits] = useState("");
  const [options, setOptions] = useState<Options | null>(null);
  const [fixed, setFixed] = useState<ScenarioStartOption[]>([]);
  const [disabledAchievements, setDisabledAchievements] = useState<string[]>([]);
  const [assetPack, setAssetPack] = useState(ASSET_PACK_STANDARD);
  const [assetPacks, setAssetPacks] = useState<AssetPackEntry[]>([]);
  const [thumbnail, setThumbnail] = useState<File | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  useEffect(() => {
    const controller = new AbortController();
    const signal = controller.signal;
    const apply = (source: ScenarioSource) => {
      setTexts(Object.fromEntries(TEXT_KEYS.map(key => [key, source[key] ?? {}])));
      setAuthor(source.author ?? "");
      setCredits(source.scenario_credits ?? "");
      setOptions(startOptionsOf(source));
      setFixed(source.scenario_fixed_options ?? []);
      setDisabledAchievements(source.scenario_disabled_achievements ?? []);
      setAssetPack(source.asset_pack ?? ASSET_PACK_STANDARD);
      setLanguage(source.language);
    };
    fetchAssetPacks(apiBaseUrl).then(packs => { if (!signal.aborted) setAssetPacks(packs); }).catch(() => {});
    const load = create
      ? Promise.all([
        fetchApi<{ city: Omit<ScenarioSource, "author" | "language"> }>(buildApiUrl(apiBaseUrl, "/api/v1/city/"), { signal }),
        fetchApi<{ language: string }>(buildApiUrl(apiBaseUrl, "/api/v1/sessions"), { signal, cache: "reload" }),
      ]).then(([{ city }, session]) => apply({ ...city, language: session.language }))
      : fetchApi<{ save: ScenarioEntry }>(buildApiUrl(apiBaseUrl, `/api/v1/saves/${encodeURIComponent(scenarioId)}?scenario=true`), { signal, cache: "reload" })
        .then(({ save }) => { setEntry(save); apply(save); });
    load.catch(e => { if (!signal.aborted) setError(saveError(e, t)); });
    return () => controller.abort();
  }, [apiBaseUrl, create, scenarioId, t]);

  const choices: Record<ValueOption, { values: number[]; label: (value: number) => string }> = {
    play_mode: { values: CITY_PLAY_MODES, label: mode => t(`newGame.playMode.${mode}`) },
    simulation_days: { values: SIMULATION_DAYS_CHOICES, label: days => t("newGame.daysOption", { days }) },
    ground_cover: { values: GROUND_COVER_TYPES, label: value => t(`groundCover.${value}`) },
  };
  const optionLabels: Record<ValueOption, string> = {
    play_mode: t("newGame.playMode.label"), simulation_days: t("newGame.simulationDaysLabel"), ground_cover: t("groundCover.label"),
  };
  const assistLabels: Record<string, string> = {
    skip_construction: t("newGame.skipConstruction.label"), free_supply: t("newGame.freeSupply.label"),
  };
  // If the default pack is not owned by the author, retain its ID as an option so resaving does not change the default.
  const packChoices = assetPacks.some(pack => pack.pack_id === assetPack) || assetPack === ASSET_PACK_STANDARD
    ? assetPacks : [...assetPacks, { pack_id: assetPack, display_name: { en: assetPack } }];

  async function save() {
    if (!options) return;
    if (TEXT_KEYS.some(key => missingEnglish(texts[key], key === "scenario_title"))) {
      setError(t("scenarios.englishRequired"));
      return;
    }
    setBusy(true); setError("");
    const body = JSON.stringify({
      ...Object.fromEntries(TEXT_KEYS.map(key => [key, compactLocalizedText(texts[key])])),
      author, scenario_credits: credits, ...options, asset_pack: assetPack,
      scenario_fixed_options: [...START_OPTIONS, ...ASSIST_OPTIONS].filter(option => fixed.includes(option)),
      scenario_disabled_achievements: ACHIEVEMENT_IDS.filter(id => disabledAchievements.includes(id)),
    });
    try {
      if (create) {
        if (thumbnail) {
          await fetchApi(buildApiUrl(apiBaseUrl, "/api/v1/sessions/thumbnail"), {
            method: "PUT", headers: { "Content-Type": "image/png" }, body: thumbnail,
          });
        } else {
          await captureSaveThumbnail();
        }
        await fetchApi(buildApiUrl(apiBaseUrl, "/api/v1/scenario-tools"), { method: "POST", headers: { "Content-Type": "application/json" }, body });
      } else {
        await fetchApi(buildApiUrl(apiBaseUrl, `/api/v1/scenarios/${encodeURIComponent(scenarioId)}`), {
          method: "PATCH", headers: { "Content-Type": "application/json" }, body,
        });
        if (thumbnail) await uploadScenarioThumbnail(apiBaseUrl, scenarioId, thumbnail);
      }
      await emit("scenarios:changed");
      onClose();
    } catch (e) { setError(saveError(e, t)); }
    finally { setBusy(false); }
  }

  return <form className="scenario-editor" onSubmit={e => { e.preventDefault(); void save(); }}>
    {error && <p role="alert" className="scenario-error">{error}</p>}
    {language !== null && options && <>
      {entry && <SaveVersionInfo entry={entry} />}
      <LocalizedTextFields disabled={busy} value={texts} onChange={setTexts} fields={[
        { key: "scenario_title", label: t("achievements.scenarioTitleLabel"), maxLength: 160 },
        { key: "scenario_description", label: t("achievements.scenarioDescriptionLabel"), maxLength: 8000, multiline: true },
        { key: "scenario_city_name", label: t("scenarios.initialCityName"), maxLength: 120 },
      ]} />
      <label className="scenario-info__field"><span>{t("scenarios.author")}</span>
        <input type="text" className="scenario-info__input" value={author} maxLength={120} disabled={busy} onChange={e => setAuthor(e.target.value)} /></label>
      <label className="scenario-info__field"><span>{t("scenarios.credits")}</span>
        <textarea className="scenario-info__textarea" rows={4} value={credits} maxLength={4000} disabled={busy} onChange={e => setCredits(e.target.value)} /></label>
      <section className="scenario-group">
        <h3 className="scenario-group-title">{t("scenarios.startSettings")}</h3>
        <p className="scenario-hint">{t("scenarios.startSettingsHint")}</p>
        <div className="scenario-start-row" data-option="language">
          <span>{t("scenarios.cityLanguage")}</span>
          <span className="scenario-start-value">{t(`settings.language.${language}`, { defaultValue: language })}</span>
          <label className="scenario-start-changeable">
            <input type="checkbox" checked disabled readOnly />
            {t("scenarios.changeableOption")}
          </label>
        </div>
        {START_OPTIONS.map(option => <div className="scenario-start-row" key={option} data-option={option}>
          <span>{optionLabels[option]}</span>
          <select value={options[option]} disabled={busy} aria-label={optionLabels[option]}
            onChange={e => setOptions({ ...options, [option]: Number(e.target.value) })}>
            {choices[option].values.map(value => <option key={value} value={value}>{choices[option].label(value)}</option>)}
          </select>
          <label className="scenario-start-changeable">
            <input type="checkbox" checked={!fixed.includes(option)} disabled={busy}
              onChange={e => setFixed(e.target.checked ? fixed.filter(value => value !== option) : [...fixed, option])} />
            {t("scenarios.changeableOption")}
          </label>
        </div>)}
        {ASSIST_OPTIONS.map(option => <div className="scenario-start-row" key={option} data-option={option}>
          <span>{assistLabels[option]}</span>
          <span className="scenario-start-value" />
          <label className="scenario-start-changeable">
            <input type="checkbox" checked={!fixed.includes(option)} disabled={busy}
              onChange={e => setFixed(e.target.checked ? fixed.filter(value => value !== option) : [...fixed, option])} />
            {t("scenarios.changeableOption")}
          </label>
        </div>)}
        <div className="scenario-start-row" data-option="asset_pack">
          <span>{t("assetPack.label")}</span>
          <select value={assetPack} disabled={busy} aria-label={t("assetPack.label")} onChange={e => setAssetPack(e.target.value)}>
            <option value={ASSET_PACK_STANDARD}>{t("assetPack.standard")}</option>
            {packChoices.map(pack => <option key={pack.pack_id} value={pack.pack_id}>{resolveLocalizedText(pack.display_name, i18n.language)}</option>)}
          </select>
          <label className="scenario-start-changeable">
            <input type="checkbox" checked disabled readOnly />
            {t("scenarios.changeableOption")}
          </label>
        </div>
      </section>
      <section className="scenario-group">
        <h3 className="scenario-group-title">{t("scenarios.disabledAchievements")}</h3>
        <p className="scenario-hint">{t("scenarios.disabledAchievementsHint")}</p>
        <div className="scenario-achievements">
          {ACHIEVEMENT_IDS.map(id => (
            <label className="scenario-achievement-item" key={id} data-achievement={id} title={t(`steamAchievements.items.${id}.description`)}>
              <input
                type="checkbox"
                checked={disabledAchievements.includes(id)}
                disabled={busy}
                onChange={e => setDisabledAchievements(prev => e.target.checked
                  ? (prev.includes(id) ? prev : [...prev, id])
                  : prev.filter(value => value !== id))}
              />
              <span>{t(`steamAchievements.items.${id}.name`)}</span>
            </label>
          ))}
        </div>
      </section>
      <label className="scenario-info__field"><span>{t("achievements.scenarioImageLabel")}</span>
        {entry
          ? <ScenarioThumbnail apiBaseUrl={apiBaseUrl} scenarioId={scenarioId} revision={entry.content_revision} className="scenario-thumbnail" />
          : <div className="scenario-thumbnail" />}
        <input type="file" accept="image/png" disabled={busy} onChange={e => setThumbnail(e.target.files?.[0] ?? null)} /></label>
      <div className="scenario-actions"><button type="submit" disabled={busy}>{t("achievements.scenarioSave")}</button>
        <button type="button" disabled={busy} onClick={onClose}>{create ? t("common.cancel") : t("scenarios.close")}</button></div>
    </>}
  </form>;
}
