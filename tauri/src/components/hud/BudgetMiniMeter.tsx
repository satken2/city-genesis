/**
 * Budget display (persistent in the cockpit)
 *
 * Above, the city's funds over the last epochs as an area chart from zero. Below, a thin logarithmic meter of how many
 * times the next epoch's spending the funds cover (`FundsRatioMeter`, notched at 1 and 10). No figures are shown; the
 * budget window opened on click has both with a scale and numbers.
 *
 * - Refresh through backend REST polling every 10 seconds.
 * - Spending uses the same derivation as the budget window (utils/budgetForecast), so both show the same ratio.
 */

import { useEffect, useMemo, useState } from "react";
import { useTranslation } from "react-i18next";
import { buildApiUrl, fetchApi } from "../../utils/api";
import { deriveBudgets, expectedSpending, fundsRatio, ratioPercent } from "../../utils/budgetForecast";
import { FundsRatioMeter } from "../budget/FundsRatioMeter";
import "./BudgetMiniMeter.css";

/** Backend polling interval in milliseconds */
const POLL_INTERVAL_MS = 10_000;

/** Past epochs in the chart. The current funds follow them at the right end. */
const HISTORY_EPOCHS = 24;

type BudgetsResponse = {
  projected_required: Record<string, number>;
  projected_payment: Record<string, number>;
  category_ratio?: Record<string, number>;
  budget_tiers?: Record<string, number>;
  current_reserves?: number;
  reserves_history?: { epoch: number; reserves: number }[];
};

/** Total spending for the next epoch at the requested budgets, before cuts for lack of cash. */
function requestedSpending(res: BudgetsResponse): number {
  const ratiosPct: Record<string, number> = {};
  for (const key of Object.keys(res.projected_required)) {
    ratiosPct[key] = ratioPercent(res.category_ratio?.[key]);
  }
  const { desired } = deriveBudgets(
    ratiosPct,
    res.projected_required,
    res.budget_tiers ?? {},
    res.current_reserves ?? 0,
  );
  return Object.values(expectedSpending(desired, res.projected_payment)).reduce((sum, v) => sum + v, 0);
}

/** Line and area paths in a 100×100 box, stretched to the widget. A single point becomes a level line. */
function chartPaths(values: number[]): { line: string; area: string } {
  const points = values.length === 1 ? [values[0], values[0]] : values;
  const max = Math.max(0, ...points);
  const range = max - Math.min(0, ...points) || 1;
  const y = (value: number) => (((max - value) / range) * 100).toFixed(2);
  const line = points.map((value, i) => `${i ? "L" : "M"}${((i / (points.length - 1)) * 100).toFixed(2)} ${y(value)}`).join("");
  return { line, area: `${line}L100 ${y(0)}L0 ${y(0)}Z` };
}

export function BudgetMiniMeter({
  apiBaseUrl,
  onOpen,
}: {
  apiBaseUrl: string;
  onOpen: () => void;
}) {
  const { t } = useTranslation();
  const [data, setData] = useState<BudgetsResponse | null>(null);

  useEffect(() => {
    if (!apiBaseUrl) return;

    const controller = new AbortController();
    let cancelled = false;

    async function refresh() {
      try {
        const res = await fetchApi<BudgetsResponse>(
          buildApiUrl(apiBaseUrl, "/api/v1/city/budgets"),
          { signal: controller.signal },
        );
        if (!cancelled) setData(res);
      } catch {
        // Keep the previous value on retrieval failure (including aborts) to avoid flicker.
      }
    }

    void refresh();
    const timer = setInterval(() => void refresh(), POLL_INTERVAL_MS);
    return () => {
      cancelled = true;
      controller.abort();
      clearInterval(timer);
    };
  }, [apiBaseUrl]);

  const display = useMemo(() => {
    if (!data) return null;
    const funds = data.current_reserves ?? 0;
    const history = (data.reserves_history ?? []).slice(-HISTORY_EPOCHS).map((point) => point.reserves);
    return { paths: chartPaths([...history, funds]), ratio: fundsRatio(funds, requestedSpending(data)) };
  }, [data]);

  return (
    <button
      type="button"
      id="budget"
      className="budget-mini"
      onClick={onOpen}
      title={t("taskbar.budgetMeterTooltip")}
      aria-label={t("taskbar.budgetMeterLabel")}
    >
      <svg className="budget-mini__chart" viewBox="0 0 100 100" preserveAspectRatio="none" aria-hidden="true">
        {display && (
          <>
            <path className="budget-mini__area" d={display.paths.area} />
            <path className="budget-mini__line" d={display.paths.line} />
          </>
        )}
      </svg>
      <FundsRatioMeter ratio={display?.ratio ?? null} />
    </button>
  );
}
