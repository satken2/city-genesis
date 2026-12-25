import { describeError } from "../../utils/errors";
import { PLAY_MODE_SCENARIO } from "../../constants";
import { useEffect, useState } from "react";
import { useTranslation } from "react-i18next";
import { buildApiUrl, fetchApi } from "../../utils/api";
import { usePlayMode } from "../../hooks/usePlayMode";
import { ScenarioInfoSection } from "./ScenarioInfoSection";
import type { ZoneResponse } from "../../types";
import { ResponsiveContainer, ComposedChart, Bar, Line, CartesianGrid, ReferenceLine, XAxis, YAxis, Tooltip } from "recharts";
import { resolveIntlLocale } from "../../utils/locale";
import { useGoals } from "../../hooks/useGoals";
import { GoalList } from "../common/GoalList";
import { openRegisteredWindow } from "../hud/hudCommon";
import { SatisfactionFace, getSatisfactionAppearance } from "../common/SatisfactionFace";
import { Meter } from "../common/Meter";
import { ZoneLink } from "../common/ZoneLink";
import "./AchievementsWindow.css";
import { useRemPx } from "../../hooks/useRemPx";
import { useHintbarText } from "../../utils/hintbar";

/**
 * Maximum contribution of one household to the city score.
 * The city score is twice the sum of household satisfaction (at most 1.0), so this constant follows from the
 * scoring formula.
 * Used as the chart axis maximum for score per household, matching the cockpit.
 */
const MAX_SCORE_PER_HOUSEHOLD = 2.0;

type CollapseEvent = {
  agent_id: number;
  variant: number;
  zone_id: number;
  death_count: number;
  is_path: boolean;
  // Cause of collapse ("fire" = burned down / "aging" = structural decay)
  cause?: string;
};

type ScoreDetail = {
  epoch: number;
  city_score: number;
  city_score_qol: number;
  city_score_per_household: number;
  city_score_collapse_penalty: number;
  city_score_traffic_penalty: number;
  city_score_household_count: number;
  city_score_avg_nutrition: number;
  city_score_avg_healthcare: number;
  city_score_avg_leisure: number;
  city_score_avg_env: number;
  collapse_events: CollapseEvent[];
};

type ScoreHistoryItem = {
  epoch: number;
  city_score: number;
  city_score_per_household: number;
  city_score_qol: number;
  city_score_collapse_penalty: number;
  city_score_traffic_penalty: number;
  city_score_household_count: number;
};

type ScoreResponse = {
  latest: ScoreDetail;
  history: ScoreHistoryItem[];
};

export function AchievementsWindow({ apiBaseUrl }: { apiBaseUrl: string }) {
  const { t, i18n } = useTranslation();
  useHintbarText(t("hint.achievements"));
  const remPx = useRemPx();
  const locale = resolveIntlLocale(i18n.language);
  const fmt = (value: number, digits = 1) => value.toLocaleString(locale, { maximumFractionDigits: digits });
  const [historyMode, setHistoryMode] = useState<"household" | "total">("household");
  const scenarioMode = usePlayMode(apiBaseUrl) === PLAY_MODE_SCENARIO;
  const { goals, error: goalsError } = useGoals(apiBaseUrl);
  const [scoreData, setScoreData] = useState<ScoreResponse | null>(null);
  const [zoneNames, setZoneNames] = useState<Record<number, string>>({});
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    const controller = new AbortController();

    async function load() {
      try {
        setScoreData(await fetchApi<ScoreResponse>(
          buildApiUrl(apiBaseUrl, "/api/v1/score/"),
          { signal: controller.signal }
        ));
      } catch (err) {
        if (!controller.signal.aborted) {
          setError(describeError(err));
        }
      } finally {
        setLoading(false);
      }
    }

    load();
    return () => controller.abort();
  }, [apiBaseUrl]);

  // 焼失・倒壊の一覧は地区IDしか持たないので、載っている地区の名前だけを取りに行く。取れない地区(解体済みなど)はIDで出す。
  useEffect(() => {
    const zoneIds = [...new Set(scoreData?.latest.collapse_events.map((evt) => evt.zone_id) ?? [])];
    if (zoneIds.length === 0) return;
    const controller = new AbortController();
    void Promise.allSettled(zoneIds.map((zoneId) =>
      fetchApi<ZoneResponse>(buildApiUrl(apiBaseUrl, "/api/v1/zones/{id}", String(zoneId)), { signal: controller.signal })
    )).then((results) => {
      if (controller.signal.aborted) return;
      const names: Record<number, string> = {};
      results.forEach((result, index) => {
        if (result.status === "fulfilled") {
          names[zoneIds[index]] = result.value.zone.name || t("zone.titleWithId", { id: zoneIds[index] });
        }
      });
      setZoneNames(names);
    });
    return () => controller.abort();
  }, [apiBaseUrl, scoreData, t]);

  if (loading || (!goals && !goalsError)) {
    return <div className="achieve-window__loading">{t("common.loading")}</div>;
  }

  if (error || !goals) {
    return <div className="achieve-window__error">{t("common.fetchError")}: {error ?? describeError(goalsError)}</div>;
  }

  const latest = scoreData?.latest;
  const hasHistory = (scoreData?.history.length ?? 0) > 0;
  const hasHouseholds = hasHistory && (latest?.city_score_household_count ?? 0) > 0;
  const satisfaction = latest ? [
    { key: "avgNutrition", hint: "nutritionHint", value: latest.city_score_avg_nutrition },
    { key: "avgHealthcare", hint: "healthcareHint", value: latest.city_score_avg_healthcare },
    { key: "avgLeisure", hint: "leisureHint", value: latest.city_score_avg_leisure },
    { key: "avgEnv", hint: "envHint", value: latest.city_score_avg_env },
  ] : [];
  const overall = getSatisfactionAppearance((latest?.city_score_per_household ?? 0) / MAX_SCORE_PER_HOUSEHOLD);
  // The breakdown shows values before penalties. Draw penalties downward and the final score as a line.
  const history = (scoreData?.history ?? []).map((item) => {
    const divisor = historyMode === "household" ? item.city_score_household_count : 1;
    return {
      epoch: item.epoch,
      qol: divisor > 0 ? item.city_score_qol / divisor : 0,
      collapsePenalty: divisor > 0 ? -item.city_score_collapse_penalty / divisor : 0,
      trafficPenalty: divisor > 0 ? -item.city_score_traffic_penalty / divisor : 0,
      score: historyMode === "household" ? item.city_score_per_household : item.city_score,
    };
  });

  const historyMinimum = Math.floor(Math.min(0, ...history.map((item) => item.collapsePenalty + item.trafficPenalty)) * 2) / 2;

  return (
    <div className="achieve-dashboard">
      <section className="achieve-dashboard__pane" aria-labelledby="goals-title">
        <header className="achieve-dashboard__heading">
          <h2 id="goals-title">{t("achievements.title")}</h2>
          <span>{t("achievements.completedCount", { completed: goals.goals.filter((goal) => goal.completed).length, total: goals.goals.length })}</span>
          {scenarioMode && (
            <button className="achieve-dashboard__edit-goals" type="button" onClick={() => void openRegisteredWindow("goal_edit")}>
              {t("achievements.editGoals")}
            </button>
          )}
        </header>
        <ScenarioInfoSection apiBaseUrl={apiBaseUrl} scenarioMode={scenarioMode} />
        {goals.goals.length === 0
          ? <p className="achieve-dashboard__empty">{t("achievements.noGoals")}</p>
          : <div className="achieve-dashboard__goals"><GoalList goals={goals.goals} detailed /></div>}
      </section>

      <section className="achieve-dashboard__pane" aria-labelledby="resident-score-title">
        <header className="achieve-dashboard__heading">
          <h2 id="resident-score-title">{t("achievements.scoreTitle")}</h2>
          {hasHistory && latest && <span>{t("achievements.epochLabel", { epoch: latest.epoch })}</span>}
        </header>
        {!hasHistory || !latest ? <p className="achieve-dashboard__empty">{t("achievements.noHistory")}</p> : <>
          <div className="resident-score-summary">
            {hasHouseholds ? (
              <div className="resident-score-summary__main">
                <SatisfactionFace value={overall.fraction} size={remPx(3.7)} />
                <div>
                  <strong className="resident-score-summary__value">{fmt(latest.city_score_per_household / MAX_SCORE_PER_HOUSEHOLD * 100, 0)}<small>%</small></strong>
                  <span>{t(`satisfaction.${overall.key}`)}</span>
                </div>
              </div>
            ) : <p className="achieve-dashboard__note">{t("achievements.noHouseholds")}</p>}
            <dl className="resident-score-summary__totals">
              <dt>{t("achievements.qolScore")}</dt><dd>+{fmt(latest.city_score_qol)}</dd>
              <dt>{t("achievements.collapsePenalty")}</dt>
              <dd className={latest.city_score_collapse_penalty > 0 ? "resident-score-penalty" : undefined}>−{fmt(latest.city_score_collapse_penalty)}</dd>
              <dt>{t("achievements.trafficPenalty")}</dt>
              <dd className={latest.city_score_traffic_penalty > 0 ? "resident-score-penalty" : undefined}>−{fmt(latest.city_score_traffic_penalty)}</dd>
              <dt>{t("achievements.currentScore")}</dt><dd><strong>{fmt(latest.city_score)}</strong></dd>
            </dl>
            {hasHouseholds && (
              <div className="resident-score-summary__meter" role="meter" aria-label={t("achievements.perHouseholdScore")}
                aria-valuemin={0} aria-valuemax={MAX_SCORE_PER_HOUSEHOLD} aria-valuenow={latest.city_score_per_household}
                aria-valuetext={`${fmt(latest.city_score_per_household, 2)} / ${fmt(MAX_SCORE_PER_HOUSEHOLD)} ${t("achievements.points")}`}>
                <Meter value={overall.fraction} color={overall.color} />
              </div>
            )}
          </div>

          {hasHouseholds && (
            <section className="resident-satisfaction">
              <h3 className="agent-detail-section-title">{t("achievements.satisfactionTitle")}</h3>
              {satisfaction.map((item) => {
                const appearance = getSatisfactionAppearance(item.value);
                return (
                  <div className="resident-satisfaction-row" key={item.key}>
                    <div className="resident-satisfaction-row__label">
                      {t(`achievements.${item.key}`)}<span>{t(`achievements.${item.hint}`)}</span>
                    </div>
                    <div role="meter" aria-label={t(`achievements.${item.key}`)} aria-valuemin={0} aria-valuemax={100} aria-valuenow={appearance.fraction * 100}>
                      <Meter value={appearance.fraction} color={appearance.color} />
                    </div>
                    <strong>{fmt(appearance.fraction * 100, 0)}%</strong>
                  </div>
                );
              })}
            </section>
          )}

          <section className="resident-score-history">
            <h3 className="agent-detail-section-title">{t("achievements.scoreHistory")}</h3>
            <div className="resident-score-history__bar">
              <div className="resident-score-modes" role="group" aria-label={t("achievements.scoreHistory")}>
                {(["household", "total"] as const).map((mode) => <button key={mode} type="button" aria-pressed={historyMode === mode} onClick={() => setHistoryMode(mode)}>{t(mode === "household" ? "achievements.perHouseholdScore" : "achievements.currentScore")}</button>)}
              </div>
              <div className="resident-score-legend">
                <span><i style={{ background: "#4ea1ff" }} />{t("achievements.qolScore")}</span>
                <span><i style={{ background: "#ff9a9a" }} />{t("achievements.collapsePenalty")}</span>
                <span><i style={{ background: "#f2b66d" }} />{t("achievements.trafficPenalty")}</span>
                <span><i className="resident-score-legend__line" />{t("achievements.finalScore")}</span>
              </div>
            </div>
            <div className="resident-score-chart">
              <ResponsiveContainer width="100%" height="100%">
                <ComposedChart data={history} stackOffset="sign" margin={{ top: 8, right: 12, bottom: 4, left: 0 }} accessibilityLayer>
                  <CartesianGrid vertical={false} stroke="var(--ui-line)" />
                  <XAxis dataKey="epoch" tick={{ fill: "var(--ui-text-label)", fontSize: "1rem" }} minTickGap={24} tickLine={false} />
                  <YAxis domain={historyMode === "household" ? [historyMinimum, MAX_SCORE_PER_HOUSEHOLD] : ["auto", "auto"]} ticks={historyMode === "household" ? [-1, -0.5, 0, 0.5, 1, 1.5, 2].filter((value) => value >= historyMinimum) : undefined} tick={{ fill: "var(--ui-text-label)", fontSize: "1rem" }} tickFormatter={(value: number) => fmt(value)} width={remPx(4.63)} tickLine={false} />
                  <ReferenceLine y={0} stroke="var(--ui-text-label)" />
                  <Tooltip content={({ active, payload, label }) => active && payload?.length ? <div className="resident-score-tooltip"><strong>{t("achievements.epochLabel", { epoch: label })}</strong>{payload.map((entry) => <div key={String(entry.dataKey)}>{entry.name}: {fmt(Number(entry.value), 2)} {t("achievements.points")}</div>)}</div> : null} />
                  <Bar dataKey="qol" name={t("achievements.qolScore")} stackId="score" fill="#4ea1ff" maxBarSize={30} isAnimationActive={false} />
                  <Bar dataKey="collapsePenalty" name={t("achievements.collapsePenalty")} stackId="score" fill="#ff9a9a" maxBarSize={30} isAnimationActive={false} />
                  <Bar dataKey="trafficPenalty" name={t("achievements.trafficPenalty")} stackId="score" fill="#f2b66d" maxBarSize={30} isAnimationActive={false} />
                  <Line dataKey="score" name={t("achievements.finalScore")} stroke="var(--ui-text)" strokeWidth={2} dot={{ r: 2 }} isAnimationActive={false} />
                </ComposedChart>
              </ResponsiveContainer>
            </div>
          </section>

          <section className="resident-disasters">
            <h3 className="agent-detail-section-title">{t("achievements.disasterList")} ({latest.collapse_events.length})</h3>
            {latest.collapse_events.length === 0 ? (
              <p className="achieve-dashboard__note">{t("achievements.disasterNoData")}</p>
            ) : (
              <table className="resident-disasters__table">
                <tbody>
                  {latest.collapse_events.map((evt, idx) => (
                    <tr key={idx}>
                      <td>{evt.is_path ? t("achievements.disasterTypePath") : t("achievements.disasterTypeBuilding")}</td>
                      <td>{evt.cause === "fire" ? t("achievements.disasterCauseFire") : t("achievements.disasterCauseAging")}</td>
                      <td>
                        {zoneNames[evt.zone_id] !== undefined
                          ? <ZoneLink zoneId={evt.zone_id} zoneName={zoneNames[evt.zone_id]} />
                          : `${t("achievements.disasterZone")}: ${evt.zone_id}`}
                      </td>
                      <td className={evt.death_count > 0 ? "resident-disasters__deaths" : undefined}>
                        {evt.death_count}{t("achievements.disasterDeaths")}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            )}
          </section>
        </>}
      </section>
    </div>
  );
}
