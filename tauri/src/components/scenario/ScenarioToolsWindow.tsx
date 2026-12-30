import { describeError } from "../../utils/errors";
import { useCallback, useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import { invoke } from "@tauri-apps/api/core";
import { emit, listen } from "@tauri-apps/api/event";
import { PLAY_MODE_NORMAL, PLAY_MODE_SCENARIO } from "../../constants";
import { usePlayMode } from "../../hooks/usePlayMode";
import { useMasterData } from "../../contexts/MasterDataContext";
import { FlatTabs } from "../common/FlatTabs";
import { MasterOverrideEditor } from "./MasterOverrideEditor";
import { buildApiUrl, fetchApi } from "../../utils/api";
import { formatEpochDate, formatEpochMonth, monthName } from "../../utils/date";
import { EPOCH_FINISHED_EVENT } from "../../utils/epochExecution";
import { sendSessionReload } from "../../utils/ipc";
import { apportionSkillCounts, type ScenarioSkillDistribution } from "../../utils/scenarioSkills";
import { resolveIntlLocale } from "../../utils/locale";
import "./ScenarioToolsWindow.css";
import { useHintbarText } from "../../utils/hintbar";

type CompleteConstructionResult = {
  completed_paths: number; completed_buildings: number; remaining_paths: number; remaining_buildings: number;
};

type ScenarioDateInfo = {
  current_date: number;
  year: number;
  month: number;
  min_year: number;
  min_month: number;
  max_year: number;
  max_month: number;
};

type ScenarioDateShiftResult = ScenarioDateInfo & { delta_days: number };

const MONTHS = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12] as const;

function yearMonthToDays(year: number, month: number): number {
  return (year - 1800) * 360 + (month - 1) * 30;
}

export function ScenarioToolsWindow({ apiBaseUrl }: { apiBaseUrl: string }) {
  const { t, i18n } = useTranslation();
  useHintbarText(t("hint.scenarioTools"));
  const playMode = usePlayMode(apiBaseUrl);
  const master = useMasterData();
  const [tab, setTab] = useState<"city" | "skills" | "master">("city");
  const [debugExecution, setDebugExecution] = useState(false);
  const [busy, setBusy] = useState(false);
  const busyRef = useRef(false);
  const [epochExecuting, setEpochExecuting] = useState(false);
  const [distribution, setDistribution] = useState<ScenarioSkillDistribution | null>(null);
  const [highRatio, setHighRatio] = useState(0);
  const [majorRatios, setMajorRatios] = useState<number[]>([]);
  const [dateInfo, setDateInfo] = useState<ScenarioDateInfo | null>(null);
  const [dateRefreshKey, setDateRefreshKey] = useState(0);
  const [targetYear, setTargetYear] = useState("");
  const [targetMonth, setTargetMonth] = useState(1);
  const [message, setMessage] = useState<{ text: string; error: boolean } | null>(null);
  const enabled = playMode === PLAY_MODE_SCENARIO && !busy && !epochExecuting;

  const errorMessage = useCallback((error: unknown) => describeError(error, t), [t]);

  const showError = useCallback((error: unknown) => setMessage({ text: errorMessage(error), error: true }), [errorMessage]);

  const acceptDistribution = useCallback((value: ScenarioSkillDistribution) => {
    setDistribution(value);
    // Retain the current value without rounding so display rounding alone does not change target population in large cities.
    setHighRatio(value.high_skill_ratio);
    setMajorRatios(value.high_skill_citizens > 0 ? value.majors.map(major => major.ratio) : value.majors.map(() => 100 / value.majors.length));
  }, []);

  const acceptDateInfo = useCallback((value: ScenarioDateInfo) => {
    setDateInfo(value);
    setTargetYear(String(value.year));
    setTargetMonth(value.month);
  }, []);

  useEffect(() => {
    const controller = new AbortController();
    void fetchApi<{ debug_execution: boolean }>(buildApiUrl(apiBaseUrl, "/api/v1/sessions"), { signal: controller.signal })
      .then(session => { if (!controller.signal.aborted) setDebugExecution(session.debug_execution); }).catch(() => {});
    return () => controller.abort();
  }, [apiBaseUrl]);

  useEffect(() => {
    let disposed = false;
    const execSub = listen<{ executing: boolean }>("epoch:executing", event => {
      if (!disposed) setEpochExecuting(event.payload.executing);
    });
    const finishedSub = listen(EPOCH_FINISHED_EVENT, () => {
      if (!disposed) setDateRefreshKey(count => count + 1);
    });
    return () => {
      disposed = true;
      void execSub.then(unlisten => unlisten());
      void finishedSub.then(unlisten => unlisten());
    };
  }, []);

  useEffect(() => {
    if (playMode !== PLAY_MODE_SCENARIO || tab !== "city") return;
    const controller = new AbortController();
    void fetchApi<ScenarioDateInfo>(buildApiUrl(apiBaseUrl, "/api/v1/scenario-tools/date"), { signal: controller.signal })
      .then(value => { if (!controller.signal.aborted) acceptDateInfo(value); })
      .catch(error => { if (!controller.signal.aborted) setMessage({ text: errorMessage(error), error: true }); });
    return () => controller.abort();
  }, [apiBaseUrl, playMode, tab, dateRefreshKey, acceptDateInfo, errorMessage]);

  useEffect(() => {
    if (playMode !== PLAY_MODE_SCENARIO || tab !== "skills") return;
    const controller = new AbortController();
    setDistribution(null);
    void fetchApi<ScenarioSkillDistribution>(buildApiUrl(apiBaseUrl, "/api/v1/scenario-tools/citizen-skills"), { signal: controller.signal })
      .then(value => { if (!controller.signal.aborted) acceptDistribution(value); })
      .catch(error => { if (!controller.signal.aborted) setMessage({ text: errorMessage(error), error: true }); });
    return () => controller.abort();
  }, [apiBaseUrl, playMode, tab, acceptDistribution, errorMessage]);

  async function runExclusive(operation: () => Promise<string>) {
    if (!enabled || busyRef.current) return;
    busyRef.current = true;
    setBusy(true);
    setMessage(null);
    try {
      await emit("epoch:executing", { executing: true });
      const text = await operation();
      setMessage({ text, error: false });
    } catch (error) {
      setMessage({ text: errorMessage(error), error: true });
    } finally {
      busyRef.current = false;
      setBusy(false);
      await emit("epoch:executing", { executing: false });
    }
  }

  const runOperation = (operation: () => Promise<string>) => runExclusive(async () => {
    const text = await operation();
    await sendSessionReload();
    return text;
  });

  async function openTool(windowType: string) {
    if (!enabled) return;
    try {
      await invoke("open_registered_window", { windowType });
    } catch (error) { setMessage({ text: errorMessage(error), error: true }); }
  }

  const validNumber = (value: number) => Number.isFinite(value) && value >= 0 && value <= 100;
  const ratioSum = majorRatios.reduce((a, b) => a + b, 0);
  const validRatios = validNumber(highRatio) && majorRatios.every(validNumber) && Math.abs(ratioSum - 100) < 1e-6;
  const highCount = distribution && validNumber(highRatio) ? Math.floor(distribution.eligible_citizens * highRatio / 100 + 0.5) : 0;
  const targetCounts = validRatios ? apportionSkillCounts(highCount, majorRatios) : majorRatios.map(() => 0);
  const locale = resolveIntlLocale(i18n.language);
  const formatRatio = (value: number) => Number.isFinite(value) ? value.toLocaleString(locale, { maximumFractionDigits: 2 }) : "—";
  const parsedYear = /^\d+$/.test(targetYear.trim()) ? Number.parseInt(targetYear.trim(), 10) : Number.NaN;
  const minDateDays = dateInfo ? yearMonthToDays(dateInfo.min_year, dateInfo.min_month) : 0;
  const maxDateDays = dateInfo ? yearMonthToDays(dateInfo.max_year, dateInfo.max_month) : 0;
  const selectedDateDays = Number.isInteger(parsedYear) ? yearMonthToDays(parsedYear, targetMonth) : Number.NaN;
  const validTargetDate = dateInfo !== null
    && Number.isInteger(parsedYear)
    && selectedDateDays >= minDateDays
    && selectedDateDays <= maxDateDays;

  return <div className="scenario-tools">
    {/* Master override editing is only for DLC development (core in debug mode), under the same condition as official signing. */}
    <FlatTabs tabs={(debugExecution ? ["city", "skills", "master"] as const : ["city", "skills"] as const)
      .map(id => ({ id, label: t(`scenarioTools.editor.${id}Tab`), disabled: busy }))}
      active={tab} onChange={value => { setTab(value); setMessage(null); }} idPrefix="scenario-tools" />
    {playMode !== null && playMode !== PLAY_MODE_SCENARIO && <p>{t("scenarioTools.editor.scenarioOnly")}</p>}
    {tab === "city" ? <div className="scenario-tools__city" role="tabpanel" id="scenario-tools-panel-city" aria-labelledby="scenario-tools-tab-city">
      <div className="scenario-tools__actions">
        <button type="button" disabled={!enabled} onClick={() => void runOperation(async () => {
          const result = await fetchApi<CompleteConstructionResult>(buildApiUrl(apiBaseUrl, "/api/v1/scenario-tools/complete-construction"), { method: "POST" });
          const remaining = result.remaining_paths + result.remaining_buildings;
          return t(remaining > 0 ? "scenarioTools.completedWithRemaining" : "scenarioTools.completed", {
            paths: result.completed_paths, buildings: result.completed_buildings, remaining,
          });
        })}>{t("scenarioTools.editor.complete")}</button>
        <button type="button" disabled={!enabled} onClick={() => void runOperation(async () => {
          const result = await fetchApi<{ privatized_agents: number }>(buildApiUrl(apiBaseUrl, "/api/v1/scenario-tools/privatize-facilities"), { method: "POST" });
          return t("scenarioTools.privatized", { count: result.privatized_agents });
        })}>{t("scenarioTools.editor.privatize")}</button>
        <button type="button" disabled={!enabled} onClick={() => void openTool("resource_edit")}>{t("taskbar.menuResourceEdit")}</button>
        <button type="button" disabled={!enabled} onClick={() => void openTool("agent_creation")}>{t("taskbar.menuAgentCreation")}</button>
        <button type="button" disabled={!enabled} onClick={() => void openTool("suburb_edit")}>{t("scenarioTools.editor.createSuburb")}</button>
        <button type="button" disabled={!enabled} onClick={() => {
          void invoke("open_parameter_edit_window").catch(error => setMessage({ text: errorMessage(error), error: true }));
        }}>{t("taskbar.menuParameterEdit")}</button>
      </div>
      <section className="scenario-tools__date" aria-labelledby="scenario-tools-date-heading">
        <h3 id="scenario-tools-date-heading">{t("scenarioTools.editor.dateTitle")}</h3>
        <p>{t("scenarioTools.editor.dateHelp")}</p>
        {dateInfo && <>
          <p>{t("scenarioTools.editor.currentDate", { date: formatEpochDate(dateInfo.current_date, locale) })}</p>
          <div className="scenario-tools__date-controls">
            <label>
              <span>{t("scenarioTools.editor.year")}</span>
              <input
                type="number"
                min={dateInfo.min_year}
                max={dateInfo.max_year}
                step={1}
                disabled={!enabled}
                value={targetYear}
                onChange={event => setTargetYear(event.currentTarget.value)}
              />
            </label>
            <label>
              <span>{t("scenarioTools.editor.month")}</span>
              <select
                disabled={!enabled}
                value={targetMonth}
                onChange={event => setTargetMonth(Number(event.currentTarget.value))}
              >
                {MONTHS.map(month => (
                  <option key={month} value={month}>{monthName(month, locale)}</option>
                ))}
              </select>
            </label>
            <button
              type="button"
              disabled={!enabled || !validTargetDate}
              onClick={() => void runOperation(async () => {
                const result = await fetchApi<ScenarioDateShiftResult>(buildApiUrl(apiBaseUrl, "/api/v1/scenario-tools/date"), {
                  method: "POST",
                  headers: { "Content-Type": "application/json" },
                  body: JSON.stringify({ year: parsedYear, month: targetMonth }),
                });
                acceptDateInfo(result);
                await emit("city:date-changed", { current_date: result.current_date });
                return t("scenarioTools.editor.dateApplied", { date: formatEpochDate(result.current_date, locale) });
              })}
            >{t("scenarioTools.editor.apply")}</button>
          </div>
          <p className={validTargetDate ? "" : "scenario-tools__error"}>
            {t("scenarioTools.editor.dateRange", {
              min: formatEpochMonth(minDateDays, locale),
              max: formatEpochMonth(maxDateDays, locale),
            })}
          </p>
        </>}
      </section>
    </div> : tab === "master" ? <div role="tabpanel" id="scenario-tools-panel-master" aria-labelledby="scenario-tools-tab-master">
      <MasterOverrideEditor apiBaseUrl={apiBaseUrl} enabled={enabled} onError={showError} />
    </div> : <div className="scenario-tools__skills" role="tabpanel" id="scenario-tools-panel-skills" aria-labelledby="scenario-tools-tab-skills">
      <p>{t("scenarioTools.editor.skillHelp", { age: distribution?.min_working_age ?? "…" })}</p>
      {distribution ? <>
        <p>{t("scenarioTools.editor.population", {
          total: distribution.eligible_citizens, high: distribution.high_skill_citizens, ratio: formatRatio(distribution.high_skill_ratio),
        })}</p>
        <label className="scenario-tools__ratio">{t("scenarioTools.editor.highRatio")}
          <input type="number" min={0} max={100} step="any" disabled={!enabled} value={Number.isFinite(highRatio) ? highRatio : ""}
            onChange={event => setHighRatio(event.currentTarget.valueAsNumber)} />%
        </label>
        <table><thead><tr>
          <th>{t("scenarioTools.editor.major")}</th><th>{t("scenarioTools.editor.current")}</th>
          <th>{t("scenarioTools.editor.targetRatio")}</th><th>{t("scenarioTools.editor.targetCount")}</th>
        </tr></thead><tbody>{distribution.majors.map((major, index) => <tr key={major.skill_id}>
          <th scope="row">{master?.skills[major.skill_id]?.display_name ?? major.skill_id}</th>
          <td>{t("scenarioTools.editor.currentMajor", { count: major.citizens, ratio: formatRatio(major.ratio) })}</td>
          <td><input type="number" aria-label={`${master?.skills[major.skill_id]?.display_name ?? major.skill_id} ${t("scenarioTools.editor.targetRatio")}`}
            min={0} max={100} step="any" disabled={!enabled} value={Number.isFinite(majorRatios[index]) ? majorRatios[index] : ""}
            onChange={event => { const value = event.currentTarget.valueAsNumber; setMajorRatios(values => values.map((old, i) => i === index ? value : old)); }} />%</td>
          <td>{validRatios ? targetCounts[index].toLocaleString(locale) : "—"}</td>
        </tr>)}</tbody></table>
        <p className={validRatios ? "" : "scenario-tools__error"}>{t("scenarioTools.editor.ratioSum", { ratio: formatRatio(ratioSum) })}</p>
        <p>{t("scenarioTools.editor.applyHelp")}</p>
        <button type="button" disabled={!enabled || !validRatios || distribution.eligible_citizens === 0}
          onClick={() => void runOperation(async () => {
            const result = await fetchApi<ScenarioSkillDistribution>(buildApiUrl(apiBaseUrl, "/api/v1/scenario-tools/citizen-skills"), {
              method: "POST", headers: { "Content-Type": "application/json" },
              body: JSON.stringify({ high_skill_ratio: highRatio, major_ratios: Object.fromEntries(distribution.majors.map((major, index) => [major.skill_id, majorRatios[index]])) }),
            });
            acceptDistribution(result);
            return t("scenarioTools.editor.applied", { count: result.updated_citizens });
          })}>{t("scenarioTools.editor.apply")}</button>
      </> : <p>{t("common.loading")}</p>}
    </div>}
    {busy && <p role="status">{t("scenarioTools.editor.running")}</p>}
    {message && <p role={message.error ? "alert" : "status"} className={message.error ? "scenario-tools__error" : ""}>{message.text}</p>}
    {debugExecution && <div className="scenario-tools__debug">
      <button type="button" disabled={!enabled} onClick={() => {
        void fetchApi(buildApiUrl(apiBaseUrl, "/api/v1/sessions"), { method: "PATCH", headers: { "Content-Type": "application/json" },
          body: JSON.stringify({ play_mode: PLAY_MODE_NORMAL }) }).catch(error => setMessage({ text: errorMessage(error), error: true }));
      }}>{t("scenarioTools.editor.exitScenario")}</button>
      {/* The core reopens the city under a new session_id, so session polling redraws every window and Unity as for an opened city. */}
      <button type="button" disabled={!enabled} onClick={() => void runExclusive(async () => {
        await fetchApi(buildApiUrl(apiBaseUrl, "/api/v1/debug/master/reload"), { method: "POST" });
        return t("scenarioTools.editor.masterReloaded");
      })}>{t("scenarioTools.editor.reloadMaster")}</button>
      <button type="button" disabled={!enabled} onClick={() => void runExclusive(async () => {
        await fetchApi(buildApiUrl(apiBaseUrl, "/api/v1/debug/parameters/reload"), { method: "POST" });
        return t("scenarioTools.editor.parametersReloaded");
      })}>{t("scenarioTools.editor.reloadParameters")}</button>
    </div>}
  </div>;
}
