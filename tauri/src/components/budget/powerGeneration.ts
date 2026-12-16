import type { AgentMasterEntry } from "../../types";
import { epochsToYears } from "./publicServiceTrend";

/**
 * One completed epoch of actual high-voltage electricity supply by generator variant
 * returned by GET /api/v1/stats/power-generation.
 */
export type PowerGenerationHistoryPoint = {
  epoch: number;
  by_variant: Record<string, number>;
};

export type PowerGenerationStatsData = {
  epoch: number;
  unit: string;
  variants: number[];
  history: PowerGenerationHistoryPoint[];
};

export type PowerGenerationSeries = {
  variant: number;
  /** Recharts dataKey (variant ID string). */
  key: string;
  name: string;
  color: string;
};

export type PowerGenerationChartRow = {
  epoch: number;
  years: number;
  total: number;
  [variantKey: string]: number;
};

/** Shared chart series tokens from App.css in CVD-distinguishable order. */
const SERIES_COLORS = [
  "var(--flat-series-1)",
  "var(--flat-series-2)",
  "var(--flat-series-3)",
  "var(--flat-series-4)",
  "var(--flat-series-5)",
  "var(--flat-series-6)",
  "var(--flat-series-7)",
  "var(--flat-series-8)",
] as const;

/**
 * Build stacked bar series definitions for power plant variants that supplied electricity in at least one epoch.
 *
 * Colors are assigned from the full sorted variant catalog so adding a new generator type later does not shift
 * existing colors. Constant-output sources (negative production_headroom: renewables, nuclear) stack below
 * demand-following sources (thermal), matching the two-stage dispatch order in the grid.
 */
export function buildPowerGenerationSeries(
  data: PowerGenerationStatsData | null | undefined,
  agentsMaster: Record<number, AgentMasterEntry> | undefined,
): PowerGenerationSeries[] {
  if (!data || data.history.length === 0) return [];

  const catalog = [...data.variants].sort((a, b) => a - b);
  const colorByVariant = new Map<number, string>();
  catalog.forEach((variant, index) => {
    colorByVariant.set(variant, SERIES_COLORS[index % SERIES_COLORS.length]);
  });

  const activeVariants = new Set<number>();
  for (const point of data.history) {
    for (const [key, value] of Object.entries(point.by_variant)) {
      const variant = Number(key);
      if (Number.isFinite(variant) && Number(value) > 0) {
        activeVariants.add(variant);
      }
    }
  }
  if (activeVariants.size === 0) return [];

  const isConstantOutput = (variant: number): boolean => {
    const headroom = agentsMaster?.[variant]?.production_headroom;
    return typeof headroom === "number" && headroom < 0;
  };

  return [...activeVariants]
    .sort((a, b) => {
      const rankDiff = (isConstantOutput(a) ? 0 : 1) - (isConstantOutput(b) ? 0 : 1);
      return rankDiff !== 0 ? rankDiff : a - b;
    })
    .map((variant) => ({
      variant,
      key: String(variant),
      name: agentsMaster?.[variant]?.display_name ?? String(variant),
      color: colorByVariant.get(variant) ?? SERIES_COLORS[0],
    }));
}

/**
 * Convert raw MWh history into Recharts rows scaled to the electricity tab's display unit (kWh),
 * using the same relative-years X axis as PublicServiceTrendChart.
 */
export function buildPowerGenerationRows(
  data: PowerGenerationStatsData | null | undefined,
  series: PowerGenerationSeries[],
  simulationDays: number,
  quantityScale: number,
): PowerGenerationChartRow[] {
  if (!data || data.history.length === 0 || series.length === 0) return [];

  const currentEpoch = data.epoch;
  return data.history.map((point) => {
    const row: PowerGenerationChartRow = {
      epoch: point.epoch,
      years: epochsToYears(point.epoch - currentEpoch, simulationDays),
      total: 0,
    };
    let total = 0;
    for (const item of series) {
      const raw = Number(point.by_variant[item.key] ?? 0);
      const scaled = Number.isFinite(raw) && raw > 0 ? raw * quantityScale : 0;
      row[item.key] = scaled;
      total += scaled;
    }
    row.total = total;
    return row;
  });
}
