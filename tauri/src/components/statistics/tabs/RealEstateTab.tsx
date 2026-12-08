/**
 * Real estate statistics tab component.
 *
 * Fetches and visualizes current supply, occupancy, vacancy rate, and demand pressure by
 * floor type, plus rent and Land price histories, from GET /api/v1/stats/realestate.
 *
 * Layout:
 * - Equal left/right split.
 *   - Left column: real estate supply/demand table (by use, with vacancy progress bars
 *     and demand pressure badges).
 *   - Right column: vertical split (half height each).
 *     - Top right: average rent history (LineChart).
 *     - Bottom right: average Land price history (LineChart).
 */

import { useMemo, useState } from "react";
import { useTranslation } from "react-i18next";
import {
  LineChart,
  Line,
  XAxis,
  YAxis,
  CartesianGrid,
  Tooltip,
  ResponsiveContainer,
} from "recharts";
import { useEpochCachedStats } from "../useEpochCache";
import { resolveIntlLocale } from "../../../utils/locale";
import { formatExactAmount } from "../../../utils/money";
import "./RealEstateTab.css";
import { useRemPx } from "../../../hooks/useRemPx";

// --- Type definitions ---

type FloorPoint = {
  space_type: number;
  space_type_name: string;
  capacity: number;
  occupied: number;
  vacancy: number;
  vacancy_rate: number;
  demand_pressure: number;
};

type HistoryPoint = {
  epoch: number;
  average_rent: number;
  average_land_price: number;
};

type Scope = {
  zone_id: number | null;
  name: string | null;
  current_floors: FloorPoint[];
  history: HistoryPoint[];
};

type RealEstateStats = {
  epoch: number;
  scopes: Scope[];
};

const CHART_MARGIN = { top: 10, right: 15, left: -5, bottom: 5 };

/** i18n key for a floor type name (space_type_name) returned by the real estate API. */
export function spaceTypeLabelKey(name: string): string {
  switch (name) {
    case "residence":
      return "display.subSpaceResidence";
    case "retail":
      return "display.subSpaceRetail";
    case "factory":
      return "display.subSpaceFactory";
    case "office":
      return "display.subSpaceOffice";
    case "lodging":
      return "display.subSpaceLodging";
    default:
      return "display.subSpaceOther";
  }
}

export function RealEstateTab({ apiBaseUrl }: { apiBaseUrl: string }) {
  const { t, i18n } = useTranslation();
  const locale = resolveIntlLocale(i18n.language);
  const money = (value: number) => formatExactAmount(value, locale);
  const remPx = useRemPx();
  const { data, loading, error } = useEpochCachedStats<RealEstateStats>(
    apiBaseUrl,
    "/api/v1/stats/realestate"
  );

  const [selectedScopeKey, setSelectedScopeKey] = useState("city");

  const scopes = data?.scopes ?? [];

  const currentScope = useMemo(() => {
    if (selectedScopeKey === "city") {
      return scopes.find((s) => s.zone_id === null);
    }
    return scopes.find((s) => String(s.zone_id) === selectedScopeKey);
  }, [scopes, selectedScopeKey]);

  if (loading) {
    return <div className="realestate-tab__loading">{t("common.loading")}</div>;
  }

  if (error || !currentScope || !data) {
    return (
      <div className="realestate-tab__error">
        {t("common.fetchError")}
        {error ? `: ${error}` : ""}
      </div>
    );
  }

  return (
    <div className="realestate-tab">
      {/* Header (scope selection) */}
      <header className="realestate-tab__header">
        <div className="scope-selector">
          <label htmlFor="realestate-scope-select" className="scope-selector__label">
            {t("statistics.scopeLabel", "集計範囲:")}
          </label>
          <select
            id="realestate-scope-select"
            className="scope-selector__select"
            value={selectedScopeKey}
            onChange={(e) => setSelectedScopeKey(e.target.value)}
          >
            <option value="city">{t("statistics.cityWide", "都市全体")}</option>
            {scopes
              .filter((s) => s.zone_id !== null)
              .map((s) => (
                <option key={s.zone_id} value={String(s.zone_id)}>
                  {s.name || `地区 #${s.zone_id}`}
                </option>
              ))}
          </select>
        </div>
      </header>

      <div className="realestate-tab__body">
        {/* Left column: current supply/demand */}
        <div className="realestate-tab__left">
          <div className="realestate-card">
            <h3 className="agent-detail-section-title realestate-card__title">
              {t("statistics.realestateTitle", "不動産需給状況")}
            </h3>
            <div className="realestate-table-container">
              <table className="realestate-table">
                <thead>
                  <tr>
                    <th>{t("statistics.floorType", "用途")}</th>
                    <th className="text-right">{t("statistics.floorCapacity", "供給容量")}</th>
                    <th className="text-right">{t("statistics.floorOccupied", "占有量")}</th>
                    <th className="text-right">{t("statistics.floorVacancy", "空き")}</th>
                    <th className="text-right">{t("statistics.floorVacancyRate", "空室率")}</th>
                    <th className="text-right">{t("statistics.floorDemandPressure", "需要圧")}</th>
                  </tr>
                </thead>
                <tbody>
                  {currentScope.current_floors.map((floor) => {
                    const occPercent = floor.capacity > 0 ? (floor.occupied / floor.capacity) * 100 : 0;
                    const vacPercent = floor.vacancy_rate * 100;
                    return (
                      <tr key={floor.space_type}>
                        <td className="font-semibold">{t(spaceTypeLabelKey(floor.space_type_name))}</td>
                        <td className="text-right">
                          {floor.capacity.toLocaleString(undefined, { minimumFractionDigits: 1, maximumFractionDigits: 1 })} ㎡
                        </td>
                        <td className="text-right">
                          {floor.occupied.toLocaleString(undefined, { minimumFractionDigits: 1, maximumFractionDigits: 1 })} ㎡
                        </td>
                        <td className="text-right">
                          {floor.vacancy.toLocaleString(undefined, { minimumFractionDigits: 1, maximumFractionDigits: 1 })} ㎡
                        </td>
                        <td className="text-right">
                          <div className="vacancy-cell">
                            <span className="vacancy-rate">{vacPercent.toFixed(1)}%</span>
                            <div className="vacancy-bar-bg">
                              <div
                                className="vacancy-bar-fill"
                                style={{ width: `${Math.min(occPercent, 100)}%` }}
                              />
                            </div>
                          </div>
                        </td>
                        <td className="text-right">
                          <span className={`demand-pressure-badge ${floor.demand_pressure > 0 ? "has-pressure" : ""}`}>
                            {floor.demand_pressure.toLocaleString(undefined, { minimumFractionDigits: 1, maximumFractionDigits: 1 })}
                          </span>
                        </td>
                      </tr>
                    );
                  })}
                </tbody>
              </table>
            </div>
          </div>
        </div>

        {/* Right column: line charts */}
        <div className="realestate-tab__right">
          {/* Top right: rent history */}
          <div className="realestate-card realestate-card--half">
            <h3 className="agent-detail-section-title realestate-card__title">
              {t("statistics.realestateRentTrend", "平均賃料の推移")}
            </h3>
            <div className="realestate-chart-container">
              {currentScope.history.length === 0 ? (
                <div className="realestate-tab__empty">{t("statistics.noData", "時系列データがまだありません。")}</div>
              ) : (
                <ResponsiveContainer width="100%" height="100%">
                  <LineChart
                    data={currentScope.history}
                    margin={CHART_MARGIN}
                  >
                    <CartesianGrid strokeDasharray="3 3" stroke="var(--flat-raised-hover)" horizontal={true} vertical={false} />
                    <XAxis dataKey="epoch" stroke="var(--flat-text-label)" fontSize="0.83rem" />
                    <YAxis width={remPx(5.56)} stroke="var(--flat-text-label)" fontSize="0.83rem" tickFormatter={money} />
                    <Tooltip
                      formatter={(value) => money(Number(value))}
                      contentStyle={{ background: "var(--ui-pop-bg)", border: "none", borderRadius: "var(--ui-well-radius)", boxShadow: "var(--ui-pop-edge)" }}
                      itemStyle={{ fontSize: "0.93rem" }}
                      labelStyle={{ fontSize: "0.93rem", fontWeight: "bold", color: "var(--flat-text-label)" }}
                    />
                    <Line
                      type="monotone"
                      dataKey="average_rent"
                      stroke="var(--flat-series-1)"
                      strokeWidth={2}
                      dot={{ r: 2 }}
                      name={t("statistics.averageRent", "平均賃料")}
                    />
                  </LineChart>
                </ResponsiveContainer>
              )}
            </div>
          </div>

          {/* Bottom right: Land price history */}
          <div className="realestate-card realestate-card--half">
            <h3 className="agent-detail-section-title realestate-card__title">
              {t("statistics.realestateLandPriceTrend", "平均地価の推移（m²あたり）")}
            </h3>
            <div className="realestate-chart-container">
              {currentScope.history.length === 0 ? (
                <div className="realestate-tab__empty">{t("statistics.noData", "時系列データがまだありません。")}</div>
              ) : (
                <ResponsiveContainer width="100%" height="100%">
                  <LineChart
                    data={currentScope.history}
                    margin={CHART_MARGIN}
                  >
                    <CartesianGrid strokeDasharray="3 3" stroke="var(--flat-raised-hover)" horizontal={true} vertical={false} />
                    <XAxis dataKey="epoch" stroke="var(--flat-text-label)" fontSize="0.83rem" />
                    <YAxis width={remPx(5.56)} stroke="var(--flat-text-label)" fontSize="0.83rem" tickFormatter={money} />
                    <Tooltip
                      formatter={(value) => money(Number(value))}
                      contentStyle={{ background: "var(--ui-pop-bg)", border: "none", borderRadius: "var(--ui-well-radius)", boxShadow: "var(--ui-pop-edge)" }}
                      itemStyle={{ fontSize: "0.93rem" }}
                      labelStyle={{ fontSize: "0.93rem", fontWeight: "bold", color: "var(--flat-text-label)" }}
                    />
                    <Line
                      type="monotone"
                      dataKey="average_land_price"
                      stroke="var(--flat-series-1)"
                      strokeWidth={2}
                      dot={{ r: 2 }}
                      name={t("parcel.landPrice", "平均地価")}
                    />
                  </LineChart>
                </ResponsiveContainer>
              )}
            </div>
          </div>
        </div>
      </div>
    </div>
  );
}
