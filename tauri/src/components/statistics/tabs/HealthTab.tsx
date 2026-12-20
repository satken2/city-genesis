/**
 * Health and sanitation tab component.
 *
 * Content of the statistics window's "Health and sanitation" tab. Fetches and displays city-wide
 * and per-District health statistics (life expectancy history + sanitation/healthcare fulfillment
 * distributions) from GET /api/v1/stats/health. Data is not fetched again until the Epoch changes
 * (cached by useEpochCachedStats).
 *
 * Layout:
 * - Top: scope dropdown (entire city / individual Districts), then a thin bar showing how Households'
 *   exercise need is covered (walking, parks and gymnasiums, fitness services, shortfall).
 * - Middle (upper half): two columns.
 *     - Left (50%): life expectancy line chart, showing the average age of deceased Citizens.
 *     - Right (50%): death-age distribution (stacked horizontal bars by five-year age band and
 *       cause of death). Aggregated only city-wide, so show guidance when a District is selected.
 * - Bottom (lower half): three columns of Household fulfillment distributions (horizontal bars with no gaps):
 *   sanitation, healthcare and exercise.
 */

import { useMemo, useState } from "react";
import { useTranslation } from "react-i18next";
import {
  LineChart,
  Line,
  BarChart,
  Bar,
  XAxis,
  YAxis,
  CartesianGrid,
  Tooltip,
  Legend,
  ResponsiveContainer,
} from "recharts";
import { useEpochCachedStats } from "../useEpochCache";
import "./HealthTab.css";
import { useRemPx } from "../../../hooks/useRemPx";

// --- Backend GET /api/v1/stats/health response types ---

type HistoryPoint = {
  epoch: number;
  avg_death_age: number | null;
};

type DistributionPoint = {
  bin: string;
  count: number;
};

/** One age band in the death-age distribution. Keys other than band contain death counts by cause. */
type DeathAgeBand = {
  band: string;
  natural: number;
  sanitation: number;
  orphan: number;
  traffic: number;
  collapse: number;
};

type DeathAgeDistribution = {
  /** Number of historical Epochs included in the aggregation. */
  epochs: number;
  /** Ascending age bands (0–4 → 85+). */
  bands: DeathAgeBand[];
};

type Scope = {
  zone_id: number | null;
  name: string | null;
  history: HistoryPoint[];
  sanitation_distribution: DistributionPoint[];
  healthcare_distribution: DistributionPoint[];
  /** Death counts by cause and age band. Available only city-wide; null for District scopes. */
  death_age_distribution: DeathAgeDistribution | null;
  exercise_distribution: DistributionPoint[];
  exercise_sources: ExerciseSources;
};

/** Exercise Households got in the latest Epoch (sessions), and what they need in total. */
type ExerciseSources = {
  walk: number;
  facilities: number;
  fitness: number;
  need: number;
};

type HealthStats = {
  epoch: number;
  scopes: Scope[];
};

/** Causes in the death-age distribution. Stacking follows this array's order. */
const DEATH_CAUSES = [
  { key: "natural", labelKey: "statistics.deathCauseNatural", color: "var(--flat-series-1)" },
  { key: "sanitation", labelKey: "statistics.deathCauseSanitation", color: "var(--flat-series-2)" },
  { key: "orphan", labelKey: "statistics.deathCauseOrphan", color: "var(--flat-series-3)" },
  { key: "traffic", labelKey: "statistics.deathCauseTraffic", color: "var(--flat-series-4)" },
  { key: "collapse", labelKey: "statistics.deathCauseCollapse", color: "var(--flat-series-5)" },
] as const;

/** Sources of exercise in the order Households use them: walking first, then public facilities, then fitness services. */
const EXERCISE_SOURCES = [
  { key: "walk", labelKey: "statistics.exerciseWalk", color: "var(--flat-series-1)" },
  { key: "facilities", labelKey: "statistics.exerciseFacilities", color: "var(--flat-series-2)" },
  { key: "fitness", labelKey: "statistics.exerciseFitness", color: "var(--flat-series-3)" },
] as const;

/** Share of the exercise need covered by each source, filling the need in the order Households use them. */
function exerciseShares(sources: ExerciseSources): { key: string; labelKey: string; color: string; share: number }[] {
  let rest = sources.need;
  const shares = EXERCISE_SOURCES.map((source) => {
    const used = Math.min(Math.max(sources[source.key], 0), rest);
    rest -= used;
    return { ...source, share: used / sources.need };
  });
  return [...shares, { key: "shortfall", labelKey: "statistics.exerciseShortfall", color: "var(--ui-well-bg)", share: rest / sources.need }];
}

/** Dividers between stacked segments. Match the window background behind the chart. */
const STACK_STROKE = "var(--ui-window-bg)";

const CHART_MARGIN = { top: 10, right: 15, left: 5, bottom: 5 };
const Y_AXIS_WIDTH_REM = 3.7; // Y-axis width (rem). Convert to px with useRemPx when rendering.
const AXIS_TICK = { fontSize: "0.83rem", fill: "var(--ui-text-label)" };
const TOOLTIP_STYLE = {
  background: "var(--ui-pop-bg)",
  border: "none",
  borderRadius: "var(--ui-well-radius)",
  boxShadow: "var(--ui-pop-edge)",
  fontSize: "1rem",
};

/** Household fulfillment distribution (horizontal bars with no gaps). */
function DistributionChart({ title, data }: { title: string; data: DistributionPoint[] }) {
  const { t } = useTranslation();
  const remPx = useRemPx();
  return (
    <section className="health-chart health-chart--half">
      <h3 className="agent-detail-section-title health-chart__title">{title}</h3>
      <div className="health-chart__area">
        <ResponsiveContainer width="100%" height="100%">
          <BarChart layout="vertical" data={data} barCategoryGap={0} margin={{ top: 5, right: 15, left: 15, bottom: 5 }}>
            <CartesianGrid strokeDasharray="3 3" stroke="var(--ui-line)" />
            <XAxis
              type="number"
              tick={AXIS_TICK}
              tickLine={false}
              tickFormatter={(v: number) => `${v.toLocaleString()}`}
            />
            <YAxis
              type="category"
              dataKey="bin"
              width={remPx(5.56)}
              tick={{ fontSize: "0.74rem", fill: "var(--ui-text-label)" }}
              tickLine={false}
              interval={0}
            />
            <Tooltip
              contentStyle={TOOLTIP_STYLE}
              labelStyle={{ color: "var(--ui-text)" }}
              formatter={(value: any) => [`${value} ${t("statistics.householdsUnit")}`, title]}
            />
            <Bar dataKey="count" fill="var(--flat-series-1)" />
          </BarChart>
        </ResponsiveContainer>
      </div>
    </section>
  );
}

function scopeKey(scope: Scope): string {
  return scope.zone_id == null ? "city" : String(scope.zone_id);
}

export function HealthTab({ apiBaseUrl }: { apiBaseUrl: string }) {
  const { t } = useTranslation();
  const remPx = useRemPx();
  const { data, loading, error } = useEpochCachedStats<HealthStats>(
    apiBaseUrl,
    "/api/v1/stats/health"
  );

  const [selectedKey, setSelectedKey] = useState<string>("city");

  const scope = useMemo<Scope | null>(() => {
    if (!data || data.scopes.length === 0) return null;
    return (
      data.scopes.find((s) => scopeKey(s) === selectedKey) ?? data.scopes[0]
    );
  }, [data, selectedKey]);

  // Sort descending (85+ → 0–4) to display older age bands at the top.
  const deathAgeData = useMemo<DeathAgeBand[]>(() => {
    const dist = scope?.death_age_distribution;
    if (!dist) return [];
    return [...dist.bands].reverse();
  }, [scope]);

  if (loading) {
    return <div className="health-tab__loading">{t("common.loading")}</div>;
  }
  if (error || !data || !scope) {
    return (
      <div className="health-tab__error">
        {t("common.fetchError")}
        {error ? `: ${error}` : ""}
      </div>
    );
  }

  const scopeLabel = (s: Scope): string =>
    s.zone_id == null
      ? t("statistics.cityWide")
      : s.name || `${t("statistics.tabPopulation")} #${s.zone_id}`;

  const hasHistory = scope.history.length > 0;
  const exercise = scope.exercise_sources.need > 0 ? exerciseShares(scope.exercise_sources) : null;

  return (
    <div className="health-tab">
      {/* ===== Top: aggregation scope selection ===== */}
      <header className="health-tab__header">
        <div className="health-tab__scope">
          <label className="health-tab__scope-label" htmlFor="health-scope-select">
            {t("statistics.scopeLabel")}
          </label>
          <select
            id="health-scope-select"
            className="health-tab__scope-select"
            value={selectedKey}
            onChange={(e) => setSelectedKey(e.target.value)}
          >
            {data.scopes.map((s) => (
              <option key={scopeKey(s)} value={scopeKey(s)}>
                {scopeLabel(s)}
              </option>
            ))}
          </select>
        </div>
      </header>

      {/* ===== Exercise sources: share of the need covered by each source ===== */}
      <section className="health-exercise">
        <h3 className="agent-detail-section-title health-chart__title">{t("statistics.exerciseSources")}</h3>
        {exercise ? (
          <>
            <div className="health-exercise__bar">
              {exercise.map((s) => (
                <span key={s.key} className="health-exercise__segment" style={{ flexGrow: s.share, background: s.color }} />
              ))}
            </div>
            <ul className="health-exercise__legend">
              {exercise.map((s) => (
                <li key={s.key}>
                  <span className="health-exercise__swatch" style={{ background: s.color }} />
                  {t(s.labelKey)} {Math.round(s.share * 100)}%
                </li>
              ))}
            </ul>
          </>
        ) : (
          <div className="health-chart__empty">{t("statistics.noData")}</div>
        )}
      </section>

      {/* ===== Middle: life expectancy history (left) + death-age distribution (right) ===== */}
      <div className="health-tab__top-row">
        <section className="health-chart health-chart--lifespan">
          <h3 className="agent-detail-section-title health-chart__title">{t("statistics.averageLifespan")}</h3>
          <div className="health-chart__area">
            {hasHistory ? (
              <ResponsiveContainer width="100%" height="100%">
                <LineChart data={scope.history} margin={CHART_MARGIN}>
                  <CartesianGrid strokeDasharray="3 3" stroke="var(--ui-line)" />
                  <XAxis dataKey="epoch" tick={AXIS_TICK} tickLine={false} />
                  <YAxis
                    width={remPx(Y_AXIS_WIDTH_REM)}
                    tick={AXIS_TICK}
                    tickLine={false}
                    tickFormatter={(v: number) => `${v}${t("statistics.yearsOldUnit")}`}
                    domain={[0, "auto"]}
                  />
                  <Tooltip
                    contentStyle={TOOLTIP_STYLE}
                    labelStyle={{ color: "var(--ui-text)" }}
                    formatter={(value: any) => {
                      if (value === null || value === undefined) return ["-", t("statistics.averageLifespan")];
                      return [`${value} ${t("statistics.yearsOldUnit")}`, t("statistics.averageLifespan")];
                    }}
                  />
                  <Line
                    type="monotone"
                    dataKey="avg_death_age"
                    stroke="var(--flat-series-1)"
                    strokeWidth={2}
                    dot={{ r: 3, fill: "var(--flat-series-1)", strokeWidth: 0 }}
                    activeDot={{ r: 5 }}
                    connectNulls={true}
                  />
                </LineChart>
              </ResponsiveContainer>
            ) : (
              <div className="health-chart__empty">{t("statistics.noData")}</div>
            )}
          </div>
        </section>

        {/* Death-age distribution: stacked horizontal bars by five-year age band (85+ at top) and cause of death */}
        <section className="health-chart health-chart--deaths">
          <h3 className="agent-detail-section-title health-chart__title">
            {t("statistics.deathAgeDistribution")}
            {scope.death_age_distribution && scope.death_age_distribution.epochs > 0 && (
              <span className="health-chart__subtitle">
                {t("statistics.deathAgeDistributionEpochs", {
                  count: scope.death_age_distribution.epochs,
                })}
              </span>
            )}
          </h3>
          <div className="health-chart__area">
            {scope.death_age_distribution == null ? (
              // Cause-of-death data by age band is not recorded for District scopes.
              <div className="health-chart__empty">
                {t("statistics.deathAgeDistributionCityOnly")}
              </div>
            ) : deathAgeData.every((b) =>
                DEATH_CAUSES.every((c) => b[c.key] === 0)
              ) ? (
              <div className="health-chart__empty">{t("statistics.noData")}</div>
            ) : (
              <ResponsiveContainer width="100%" height="100%">
                <BarChart
                  layout="vertical"
                  data={deathAgeData}
                  barCategoryGap={1}
                  margin={{ top: 0, right: 15, left: 0, bottom: 0 }}
                >
                  <CartesianGrid strokeDasharray="3 3" stroke="var(--ui-line)" horizontal={false} />
                  <XAxis
                    type="number"
                    tick={AXIS_TICK}
                    tickLine={false}
                    allowDecimals={false}
                    tickFormatter={(v: number) => v.toLocaleString()}
                  />
                  <YAxis
                    type="category"
                    dataKey="band"
                    width={remPx(3.7)}
                    tick={{ fontSize: "0.74rem", fill: "var(--ui-text-label)" }}
                    tickLine={false}
                    interval={0}
                  />
                  <Tooltip
                    contentStyle={TOOLTIP_STYLE}
                    labelStyle={{ color: "var(--ui-text)" }}
                    formatter={(value: any, name: any) => {
                      const cause = DEATH_CAUSES.find((c) => c.key === name);
                      return [
                        `${Number(value).toLocaleString()} ${t("statistics.people")}`,
                        cause ? t(cause.labelKey) : String(name),
                      ];
                    }}
                  />
                  <Legend
                    wrapperStyle={{ fontSize: "0.93rem" }}
                    iconSize={8}
                    formatter={(value: string) => {
                      const cause = DEATH_CAUSES.find((c) => c.key === value);
                      return cause ? t(cause.labelKey) : value;
                    }}
                  />
                  {DEATH_CAUSES.map((cause) => (
                    <Bar
                      key={cause.key}
                      dataKey={cause.key}
                      stackId="deaths"
                      fill={cause.color}
                      stroke={STACK_STROKE}
                      strokeWidth={1}
                    />
                  ))}
                </BarChart>
              </ResponsiveContainer>
            )}
          </div>
        </section>
      </div>

      {/* ===== Bottom: fulfillment distributions (lower half, three columns) ===== */}
      <div className="health-tab__bottom-row">
        <DistributionChart title={t("statistics.sanitationSatisfaction")} data={scope.sanitation_distribution} />
        <DistributionChart title={t("statistics.healthcareSatisfaction")} data={scope.healthcare_distribution} />
        <DistributionChart title={t("statistics.exerciseSatisfaction")} data={scope.exercise_distribution} />
      </div>
    </div>
  );
}
