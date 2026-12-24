/**
 * What the score of a diorama is made of: the mean of four values, less accident deaths. The core measures wealth and
 * leisure differently from the economic mode, but the names and scale are the same.
 */
import { useCallback, useEffect, useState } from "react";
import { useTranslation } from "react-i18next";
import { useEpochExecuting } from "../../hooks/useEpochExecuting";
import { buildApiUrl, fetchApi } from "../../utils/api";
import { Meter } from "../common/Meter";
import { SCORE_AXES, fetchDioramaScore, type DioramaScore } from "./dioramaApi";
import "./DioramaScoreWindow.css";

/** One fully satisfied household scores 2, as in the cockpit meter. */
const MAX_SCORE_PER_HOUSEHOLD = 2;

type CityScore = {
  city_score_per_household: number;
  city_score_collapse_penalty: number;
  city_score_traffic_penalty: number;
  city_score_household_count: number;
};

const percent = (value: number) => `${Math.round(value * 100)}%`;

export function DioramaScoreWindow({ apiBaseUrl }: { apiBaseUrl: string }) {
  const { t } = useTranslation();
  const [values, setValues] = useState<DioramaScore | null>(null);
  const [score, setScore] = useState<CityScore | null>(null);

  const refresh = useCallback(async (signal?: AbortSignal) => {
    try {
      const [nextValues, nextScore] = await Promise.all([
        fetchDioramaScore(apiBaseUrl, signal),
        fetchApi<{ latest: CityScore }>(buildApiUrl(apiBaseUrl, "/api/v1/score/"), { signal }),
      ]);
      setValues(nextValues);
      setScore(nextScore.latest);
    } catch (error) {
      if (!signal?.aborted) console.error("failed to load the diorama score", error);
    }
  }, [apiBaseUrl]);
  useEpochExecuting(() => void refresh());
  useEffect(() => {
    const controller = new AbortController();
    void refresh(controller.signal);
    return () => controller.abort();
  }, [refresh]);

  if (!values || !score) return <div className="diorama-score">{t("common.loading")}</div>;
  if (values.satisfaction === null || score.city_score_household_count === 0) {
    return <div className="diorama-score">{t("achievements.noHouseholds")}</div>;
  }

  const full = score.city_score_household_count * MAX_SCORE_PER_HOUSEHOLD;
  const penalties = [
    ["achievements.collapsePenalty", score.city_score_collapse_penalty / full],
    ["achievements.trafficPenalty", score.city_score_traffic_penalty / full],
  ] as const;

  return (
    <div className="diorama-score">
      <strong className="diorama-score__total">{percent(score.city_score_per_household / MAX_SCORE_PER_HOUSEHOLD)}</strong>
      <ul className="diorama-score__rows">
        {SCORE_AXES.map((axis) => (
          <li key={axis}>
            <span>{t(`wellbeing.satis_${axis}`)}</span>
            <Meter value={values[axis] ?? 0} />
            <span className="diorama-score__value">{percent(values[axis] ?? 0)}</span>
          </li>
        ))}
        {penalties.filter(([, value]) => value >= 0.005).map(([label, value]) => (
          <li key={label}>
            <span>{t(label)}</span>
            <span />
            <span className="diorama-score__value">−{percent(value)}</span>
          </li>
        ))}
      </ul>
    </div>
  );
}
