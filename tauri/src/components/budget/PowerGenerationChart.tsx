/**
 * Power generation mix stacked bar chart for the electricity tab of PublicFacilitiesWindow.
 *
 * Displays historical electricity actually delivered to the grid by each power plant variant,
 * scaled to the electricity tab's display unit so values compare directly with the supply/demand chart above.
 */

import { useMemo } from "react";
import { useTranslation } from "react-i18next";
import {
  Bar,
  BarChart,
  CartesianGrid,
  ResponsiveContainer,
  Tooltip,
  XAxis,
  YAxis,
} from "recharts";
import { useMasterData } from "../../contexts/MasterDataContext";
import { useRemPx } from "../../hooks/useRemPx";
import { resolveIntlLocale } from "../../utils/locale";
import { useEpochCachedStats } from "../statistics/useEpochCache";
import {
  buildPowerGenerationRows,
  buildPowerGenerationSeries,
  type PowerGenerationChartRow,
  type PowerGenerationSeries,
  type PowerGenerationStatsData,
} from "./powerGeneration";

type PowerGenerationChartProps = {
  apiBaseUrl: string;
  simulationDays: number;
  unit: string;
  quantityScale: number;
};

type TooltipProps = {
  active?: boolean;
  payload?: Array<{ payload?: PowerGenerationChartRow }>;
  series: PowerGenerationSeries[];
  unit: string;
  locale: string;
  formatLabel: (years: number) => string;
  totalLabel: string;
};

function PowerGenerationTooltip({
  active,
  payload,
  series,
  unit,
  locale,
  formatLabel,
  totalLabel,
}: TooltipProps) {
  if (!active || !payload || payload.length === 0) return null;
  const row = payload[0]?.payload;
  if (!row) return null;

  // Match the visual top-to-bottom order of the stacked bar segments.
  const entries = [...series]
    .reverse()
    .map((item) => ({ item, value: Number(row[item.key] ?? 0) }))
    .filter((entry) => entry.value > 0);
  const total = row.total;

  return (
    <div className="psp-power__tooltip">
      <div className="psp-power__tooltip-label">{formatLabel(row.years)}</div>
      {entries.length === 0 ? (
        <div className="psp-power__tooltip-row">
          <span>0 {unit}</span>
        </div>
      ) : (
        <>
          {entries.map(({ item, value }) => {
            const share = total > 0 ? Math.round((value / total) * 100) : 0;
            return (
              <div key={item.key} className="psp-power__tooltip-row">
                <span className="psp-power__tooltip-name">
                  <i className="psp-power__swatch" style={{ backgroundColor: item.color }} />
                  {item.name}
                </span>
                <span className="psp-power__tooltip-value">
                  {Math.round(value).toLocaleString(locale)} {unit} ({share}%)
                </span>
              </div>
            );
          })}
          {entries.length > 1 && (
            <div className="psp-power__tooltip-row psp-power__tooltip-total">
              <span>{totalLabel}</span>
              <span className="psp-power__tooltip-value">
                {Math.round(total).toLocaleString(locale)} {unit}
              </span>
            </div>
          )}
        </>
      )}
    </div>
  );
}

export function PowerGenerationChart({
  apiBaseUrl,
  simulationDays,
  unit,
  quantityScale,
}: PowerGenerationChartProps) {
  const { t, i18n } = useTranslation();
  const remPx = useRemPx();
  const locale = resolveIntlLocale(i18n.language);
  const masterData = useMasterData();
  const stats = useEpochCachedStats<PowerGenerationStatsData>(
    apiBaseUrl,
    "/api/v1/stats/power-generation",
  );

  const compact = useMemo(
    () => new Intl.NumberFormat(locale, { notation: "compact", maximumFractionDigits: 1 }),
    [locale],
  );
  const timeFormat = useMemo(
    () => new Intl.NumberFormat(locale, { maximumFractionDigits: 1 }),
    [locale],
  );

  const series = useMemo(
    () => buildPowerGenerationSeries(stats.data, masterData?.agents),
    [stats.data, masterData?.agents],
  );
  const rows = useMemo(
    () => buildPowerGenerationRows(stats.data, series, simulationDays, quantityScale),
    [stats.data, series, simulationDays, quantityScale],
  );

  const formatRelativeTime = (years: number) => {
    if (years === 0) return t("publicServiceTrend.current");
    const absYears = Math.abs(years);
    const value = absYears < 1 ? absYears * 12 : absYears;
    const count = Math.max(0.1, Math.round(value * 10) / 10);
    const duration = t(absYears < 1 ? "publicServiceTrend.months" : "publicServiceTrend.years", {
      count,
      amount: timeFormat.format(count),
    });
    return t(years < 0 ? "publicServiceTrend.past" : "publicServiceTrend.future", { time: duration });
  };

  return (
    <div className="psp-card psp-power">
      <div className="psp-power__header">
        <span className="psp-field__label">{t("powerGeneration.title")}</span>
      </div>

      {series.length > 0 && (
        <div className="psp-power__legend">
          {series.map((item) => (
            <span key={item.key}>
              <i className="psp-power__swatch" style={{ backgroundColor: item.color }} />
              {item.name}
            </span>
          ))}
        </div>
      )}

      <div
        className="psp-power__chart"
        role="img"
        aria-label={t("powerGeneration.chartLabel", { unit })}
      >
        {stats.loading && !stats.data ? (
          <div className="psp-power__empty">{t("common.loading")}</div>
        ) : stats.error ? (
          <div className="psp-power__error">{stats.error}</div>
        ) : rows.length === 0 ? (
          <div className="psp-power__empty">{t("common.noData")}</div>
        ) : (
          <ResponsiveContainer width="100%" height="100%">
            <BarChart
              data={rows}
              barCategoryGap="8%"
              margin={{ top: remPx(0.75), right: remPx(1), bottom: remPx(0.5), left: 0 }}
            >
              <CartesianGrid stroke="var(--ui-line)" vertical={false} />
              <XAxis
                dataKey="years"
                tickFormatter={(years: number) => timeFormat.format(Number(years))}
                minTickGap={remPx(2)}
                tick={{ fill: "var(--ui-text-label)", fontSize: "0.93rem" }}
                tickLine={false}
                axisLine={{ stroke: "var(--ui-line)" }}
                label={{
                  value: t("publicServiceTrend.yearsAxis"),
                  position: "insideBottom",
                  offset: -remPx(0.5),
                  fill: "var(--ui-text-label)",
                }}
              />
              <YAxis
                width={remPx(5)}
                tickFormatter={(value: number) => compact.format(value)}
                tick={{ fill: "var(--ui-text-label)", fontSize: "0.93rem" }}
                tickLine={false}
                axisLine={false}
              />
              <Tooltip
                cursor={{ fill: "color-mix(in srgb, var(--ui-text) 8%, transparent)" }}
                content={
                  <PowerGenerationTooltip
                    series={series}
                    unit={unit}
                    locale={locale}
                    formatLabel={formatRelativeTime}
                    totalLabel={t("powerGeneration.total")}
                  />
                }
              />
              {series.map((item) => (
                <Bar
                  key={item.key}
                  dataKey={item.key}
                  name={item.name}
                  stackId="power"
                  fill={item.color}
                  maxBarSize={remPx(2.5)}
                  isAnimationActive={false}
                />
              ))}
            </BarChart>
          </ResponsiveContainer>
        )}
      </div>
    </div>
  );
}
