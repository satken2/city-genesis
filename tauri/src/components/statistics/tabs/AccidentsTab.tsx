/**
 * Incident and accident tab component.
 *
 * Content of the statistics window's "Incidents and accidents" tab. Fetches and displays past accident
 * and disaster history, the latest Epoch's events, and related facilities from GET /api/v1/stats/accidents.
 *
 * Layout:
 * - Top third:
 *     - Left half: summary of fire, crime, traffic accident, and collapse counts in the latest Epoch.
 *     - Right half: accidental fatality history (the existing stacked bar chart).
 * - Bottom two-thirds: tabs ("Fire", "Traffic accidents", "Crime", "Building collapses").
 *     - Fire/crime: the left half is split vertically into a history chart and incident list;
 *       the right half lists fire/police stations.
 *     - Traffic accidents/collapses: the left half is split vertically into a history chart and
 *       incident list; the right half is blank.
 */

import { useState } from "react";
import { useTranslation } from "react-i18next";
import { invoke } from "@tauri-apps/api/core";
import {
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
import { useMasterData } from "../../../contexts/MasterDataContext";
import { PathLink } from "../../common/PathLink";
import { FlatTabs } from "../../common/FlatTabs";
import "./AccidentsTab.css";
import { useRemPx } from "../../../hooks/useRemPx";

// --- Backend GET /api/v1/stats/accidents response types ---

type AccidentHistoryPoint = {
  epoch: number;
  traffic_deaths: number;
  collapse_deaths: number;
  fire_count: number;
  misfire_count: number;
  traffic_accident_count: number;
  crime_count: number;
  crime_sign_count: number;
  collapse_count: number;
};

type TrafficAccidentItem = {
  id: number;
  name: string;
  center_point: number[] | null;
  path_variant: number;
};

type FireItem = {
  id: number;
  name: string;
  center_point: number[] | null;
  variant: number;
};

type CrimeItem = {
  id: number;
  name: string;
  center_point: number[] | null;
  variant: number;
};

type CollapseItem = {
  id: number;
  name: string;
  center_point: number[] | null;
  variant: number;
  zone_id: number;
  death_count: number;
  is_path: boolean;
  // Cause of collapse ("fire" = burned down / "aging" = structural decay)
  cause?: string;
};

type StationItem = {
  id: number;
  name: string;
  zone_id: number;
  zone_name: string;
  supply_production: number;
  supply_sold_amount: number;
  usage_ratio: number;
};

type AccidentsStats = {
  epoch: number;
  history: AccidentHistoryPoint[];
  latest: {
    traffic_accidents: TrafficAccidentItem[];
    fires: FireItem[];
    collapses: CollapseItem[];
    crimes: CrimeItem[];
  };
  fire_stations: StationItem[];
  police_stations: StationItem[];
};

const CHART_MARGIN = { top: 10, right: 15, left: 5, bottom: 5 };
const Y_AXIS_WIDTH_REM = 2.78; // Y-axis width (rem). Convert to px with useRemPx when rendering.
const AXIS_TICK = { fontSize: "0.83rem", fill: "var(--flat-text-label)" };
const TOOLTIP_STYLE = {
  background: "var(--ui-pop-bg)",
  border: "none",
  borderRadius: "var(--ui-well-radius)",
  boxShadow: "var(--ui-pop-edge)",
  fontSize: "1rem",
};

/**
 * Hue of each incident kind, shared by its subtab chart and the fatality chart. Incidents use the deep color, and
 * minor events in the same chart (misfires, crime signs) use the pale shade of that hue.
 */
const INCIDENT_COLORS = {
  fire: "#d83a2e",
  traffic: "#2f7ed8",
  crime: "#c99200",
  collapse: "#2e9e4f",
};

function paleShade(color: string): string {
  return `color-mix(in srgb, ${color} 40%, white)`;
}

/**
 * Meter component showing workload pressure.
 */
// goodHigh: true for metrics where higher is better (e.g. vehicle procurement rate). The default (false) is pressure
// (such as congestion), where higher is red. With goodHigh=true, reverse the colors: 100% = green, 0% = red.
export function UsageMeter({ usage_ratio, goodHigh = false }: { usage_ratio: number; goodHigh?: boolean }) {
  const pct = Math.min(Math.max(usage_ratio * 100, 0), 100);

  // For pressure metrics, color by pct itself; for positive metrics, use the shortfall (100-pct) as the severity.
  const badness = goodHigh ? 100 - pct : pct;
  let fillColor = "var(--flat-good)";
  if (badness > 80) {
    fillColor = "var(--flat-danger)";
  } else if (badness > 50) {
    fillColor = "var(--flat-warn)";
  }

  return (
    <div className="usage-meter">
      <div className="usage-meter__track">
        <div
          className="usage-meter__fill"
          style={{ width: `${pct}%`, backgroundColor: fillColor }}
        />
      </div>
      <span className="usage-meter__label" style={{ color: fillColor }}>
        {pct.toFixed(0)}%
      </span>
    </div>
  );
}

export function AccidentsTab({ apiBaseUrl, initialSubTab }: { apiBaseUrl: string; initialSubTab?: string }) {
  const { t } = useTranslation();
  const remPx = useRemPx();
  const masterData = useMasterData();
  const { data, loading, error } = useEpochCachedStats<AccidentsStats>(
    apiBaseUrl,
    "/api/v1/stats/accidents"
  );

  const [activeSubTab, setActiveSubTab] = useState<"fire" | "traffic" | "crime" | "collapse">(() =>
    initialSubTab === "traffic" || initialSubTab === "crime" || initialSubTab === "collapse" ? initialSubTab : "fire");

  // Open the building (Agent) details window.
  const openAgentDetail = (agentId: number) => {
    void invoke("open_registered_window", {
      windowType: "agent_detail",
      entityId: String(agentId),
    });
  };

  if (loading) {
    return <div className="accidents-tab__loading">{t("common.loading")}</div>;
  }
  if (error || !data) {
    return (
      <div className="accidents-tab__error">
        {t("common.fetchError")}
        {error ? `: ${error}` : ""}
      </div>
    );
  }

  const history = data.history;
  const hasHistory = history.length > 0;
  
  const processedHistory = history.map((item) => ({
    ...item,
    misfire_only: Math.max(0, item.misfire_count - item.fire_count),
  }));

  const latest = data.latest;

  const pathVariantName = (variant: number): string =>
    masterData?.paths[variant]?.display_name ?? "";
  const agentVariantName = (variant: number): string =>
    masterData?.agents[variant]?.display_name ?? "";

  const renderAxesAndGrid = () => (
    <>
      <CartesianGrid strokeDasharray="3 3" stroke="var(--flat-raised-hover)" />
      <XAxis dataKey="epoch" tick={AXIS_TICK} tickLine={false} />
      <YAxis
        width={remPx(Y_AXIS_WIDTH_REM)}
        tick={AXIS_TICK}
        tickLine={false}
        allowDecimals={false}
      />
      <Tooltip
        contentStyle={TOOLTIP_STYLE}
        labelStyle={{ color: "var(--flat-text)" }}
        labelFormatter={(label) => `${t("statistics.epochLabel")} ${label}`}
      />
    </>
  );

  const renderStationTable = (stations: StationItem[], title: string) => (
    <section className="accidents-list" style={{ flex: 1 }}>
      <h3 className="agent-detail-section-title accidents-list__title">
        {title}
        <span className="accidents-list__count">({stations.length})</span>
      </h3>
      <div className="accidents-list__body">
        {stations.length > 0 ? (
          <table className="accidents-table">
            <thead>
              <tr>
                <th>{t("statistics.columnAgent")}</th>
                <th>{t("statistics.columnDistrict")}</th>
                <th>{t("statistics.columnUsage")}</th>
              </tr>
            </thead>
            <tbody>
              {stations.map((item) => (
                <tr key={`station-${item.id}`}>
                  <td className="accidents-table__cell accidents-table__cell--name">
                    <button
                      type="button"
                      className="entity-link"
                      onClick={() => openAgentDetail(item.id)}
                    >
                      {item.name}
                    </button>
                  </td>
                  <td className="accidents-table__cell accidents-table__cell--muted">
                    {item.zone_name || `地区#${item.zone_id}`}
                  </td>
                  <td className="accidents-table__cell" style={{ width: "120px" }}>
                    <UsageMeter usage_ratio={item.usage_ratio} />
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        ) : (
          <div className="accidents-list__empty">
            {t("statistics.noData")}
          </div>
        )}
      </div>
    </section>
  );

  return (
    <div className="accidents-tab-container">
      {/* ===== Top third: summary and accidental fatality history ===== */}
      <div className="accidents-top-section">
        {/* Left half: summary cards */}
        <div className="accidents-summary-card">
          <h3 className="agent-detail-section-title accidents-summary-title">{t("statistics.summaryTitle")}</h3>
          <div className="accidents-summary-grid">
            <div className="accidents-summary-item" onClick={() => setActiveSubTab("fire")} style={{ cursor: "pointer" }}>
              <span className="accidents-summary-item__label">{t("statistics.summaryFire")}</span>
              <span className="accidents-summary-item__value">
                {latest.fires.length}
              </span>
            </div>
            <div className="accidents-summary-item" onClick={() => setActiveSubTab("crime")} style={{ cursor: "pointer" }}>
              <span className="accidents-summary-item__label">{t("statistics.summaryCrime")}</span>
              <span className="accidents-summary-item__value">
                {latest.crimes.length}
              </span>
            </div>
            <div className="accidents-summary-item" onClick={() => setActiveSubTab("traffic")} style={{ cursor: "pointer" }}>
              <span className="accidents-summary-item__label">{t("statistics.summaryTraffic")}</span>
              <span className="accidents-summary-item__value">
                {latest.traffic_accidents.length}
              </span>
            </div>
            <div className="accidents-summary-item" onClick={() => setActiveSubTab("collapse")} style={{ cursor: "pointer" }}>
              <span className="accidents-summary-item__label">{t("statistics.summaryCollapse")}</span>
              <span className="accidents-summary-item__value">
                {latest.collapses.length}
              </span>
            </div>
          </div>
        </div>

        {/* Right half: accidental fatality history */}
        <div className="accidents-deaths-chart">
          <section className="accidents-chart" style={{ height: "100%" }}>
            <h3 className="agent-detail-section-title accidents-chart__title accidents-chart__title--death">
              {t("statistics.accidentDeathsHistory")}
            </h3>
            <div className="accidents-chart__area">
              {hasHistory ? (
                <ResponsiveContainer width="100%" height="100%">
                  <BarChart data={history} margin={CHART_MARGIN}>
                    {renderAxesAndGrid()}
                    <Legend wrapperStyle={{ fontSize: "0.93rem" }} />
                    <Bar
                      dataKey="traffic_deaths"
                      name={t("statistics.trafficDeaths")}
                      stackId="d"
                      fill={INCIDENT_COLORS.traffic}
                    />
                    <Bar
                      dataKey="collapse_deaths"
                      name={t("statistics.collapseDeaths")}
                      stackId="d"
                      fill={INCIDENT_COLORS.collapse}
                      radius={[2, 2, 0, 0]}
                    />
                  </BarChart>
                </ResponsiveContainer>
              ) : (
                <div className="accidents-chart__empty">
                  {t("statistics.noData")}
                </div>
              )}
            </div>
          </section>
        </div>
      </div>

      {/* ===== Bottom two-thirds: subtab switching and details ===== */}
      <div className="accidents-bottom-section">
        <FlatTabs
          tabs={[
            { id: "fire", label: t("statistics.subTabFire") },
            { id: "traffic", label: t("statistics.subTabTraffic") },
            { id: "crime", label: t("statistics.subTabCrime") },
            { id: "collapse", label: t("statistics.subTabCollapse") },
          ]}
          active={activeSubTab}
          onChange={setActiveSubTab}
        />

        <div className="accidents-sub-tab-content">
          {activeSubTab === "fire" && (
            <div className="accidents-tab-split">
              {/* Left half */}
              <div className="accidents-tab-split__left">
                {/* Fire history chart */}
                <section className="accidents-chart" style={{ flex: 1 }}>
                  <h3 className="agent-detail-section-title accidents-chart__title accidents-chart__title--fire">
                    {t("statistics.fireCountHistory")}
                  </h3>
                  <div className="accidents-chart__area">
                    {hasHistory ? (
                      <ResponsiveContainer width="100%" height="100%">
                        <BarChart data={processedHistory} margin={CHART_MARGIN}>
                          {renderAxesAndGrid()}
                          <Legend wrapperStyle={{ fontSize: "0.93rem" }} />
                          <Bar
                            dataKey="fire_count"
                            name={t("statistics.fireCount")}
                            stackId="f"
                            fill={INCIDENT_COLORS.fire}
                          />
                          <Bar
                            dataKey="misfire_only"
                            name={t("statistics.misfireCount")}
                            stackId="f"
                            fill={paleShade(INCIDENT_COLORS.fire)}
                            radius={[2, 2, 0, 0]}
                          />
                        </BarChart>
                      </ResponsiveContainer>
                    ) : (
                      <div className="accidents-chart__empty">
                        {t("statistics.noData")}
                      </div>
                    )}
                  </div>
                </section>
                {/* Fire list */}
                <section className="accidents-list" style={{ flex: 1 }}>
                  <h3 className="agent-detail-section-title accidents-list__title">
                    {t("statistics.fireList")}
                    <span className="accidents-list__count">({latest.fires.length})</span>
                  </h3>
                  <div className="accidents-list__body">
                    {latest.fires.length > 0 ? (
                      <table className="accidents-table">
                        <thead>
                          <tr>
                            <th>{t("statistics.columnBuilding")}</th>
                            <th>{t("statistics.columnType")}</th>
                          </tr>
                        </thead>
                        <tbody>
                          {latest.fires.map((item) => (
                            <tr key={`fire-${item.id}`}>
                              <td className="accidents-table__cell accidents-table__cell--name">
                                <button
                                  type="button"
                                  className="entity-link"
                                  onClick={() => openAgentDetail(item.id)}
                                >
                                  {item.name || `#${item.id}`}
                                </button>
                              </td>
                              <td className="accidents-table__cell accidents-table__cell--muted">
                                {agentVariantName(item.variant)}
                              </td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    ) : (
                      <div className="accidents-list__empty">
                        {t("statistics.noFiresThisEpoch")}
                      </div>
                    )}
                  </div>
                </section>
              </div>
              {/* Right half: fire station list */}
              <div className="accidents-tab-split__right">
                {renderStationTable(data.fire_stations, t("statistics.fireStationsTitle"))}
              </div>
            </div>
          )}

          {activeSubTab === "traffic" && (
            <div className="accidents-tab-split">
              {/* Left half */}
              <div className="accidents-tab-split__left">
                {/* Traffic accident count history */}
                <section className="accidents-chart" style={{ flex: 1 }}>
                  <h3 className="agent-detail-section-title accidents-chart__title accidents-chart__title--traffic">
                    {t("statistics.trafficAccidentCountHistory")}
                  </h3>
                  <div className="accidents-chart__area">
                    {hasHistory ? (
                      <ResponsiveContainer width="100%" height="100%">
                        <BarChart data={history} margin={CHART_MARGIN}>
                          {renderAxesAndGrid()}
                          <Bar
                            dataKey="traffic_accident_count"
                            name={t("statistics.summaryTraffic")}
                            fill={INCIDENT_COLORS.traffic}
                            radius={[2, 2, 0, 0]}
                          />
                        </BarChart>
                      </ResponsiveContainer>
                    ) : (
                      <div className="accidents-chart__empty">
                        {t("statistics.noData")}
                      </div>
                    )}
                  </div>
                </section>
                {/* Traffic accident list */}
                <section className="accidents-list" style={{ flex: 1 }}>
                  <h3 className="agent-detail-section-title accidents-list__title">
                    {t("statistics.trafficAccidentList")}
                    <span className="accidents-list__count">
                      ({latest.traffic_accidents.length})
                    </span>
                  </h3>
                  <div className="accidents-list__body">
                    {latest.traffic_accidents.length > 0 ? (
                      <table className="accidents-table">
                        <thead>
                          <tr>
                            <th>{t("statistics.columnRoad")}</th>
                            <th>{t("statistics.columnType")}</th>
                          </tr>
                        </thead>
                        <tbody>
                          {latest.traffic_accidents.map((item) => (
                            <tr key={item.id}>
                              <td className="accidents-table__cell accidents-table__cell--name">
                                <PathLink
                                  pathId={item.id}
                                  pathName={item.name || `#${item.id}`}
                                />
                              </td>
                              <td className="accidents-table__cell accidents-table__cell--muted">
                                {pathVariantName(item.path_variant)}
                              </td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    ) : (
                      <div className="accidents-list__empty">
                        {t("statistics.noAccidentsThisEpoch")}
                      </div>
                    )}
                  </div>
                </section>
              </div>
              {/* Right half: blank */}
              <div className="accidents-tab-split__right" />
            </div>
          )}

          {activeSubTab === "crime" && (
            <div className="accidents-tab-split">
              {/* Left half */}
              <div className="accidents-tab-split__left">
                {/* Crime history chart */}
                <section className="accidents-chart" style={{ flex: 1 }}>
                  <h3 className="agent-detail-section-title accidents-chart__title">
                    {t("statistics.crimeCountHistory")}
                  </h3>
                  <div className="accidents-chart__area">
                    {hasHistory ? (
                      <ResponsiveContainer width="100%" height="100%">
                        <BarChart data={history} margin={CHART_MARGIN}>
                          {renderAxesAndGrid()}
                          <Legend wrapperStyle={{ fontSize: "0.93rem" }} />
                          <Bar
                            dataKey="crime_count"
                            name={t("statistics.crimeCount")}
                            stackId="c"
                            fill={INCIDENT_COLORS.crime}
                          />
                          <Bar
                            dataKey="crime_sign_count"
                            name={t("statistics.crimeSignCount")}
                            stackId="c"
                            fill={paleShade(INCIDENT_COLORS.crime)}
                            radius={[2, 2, 0, 0]}
                          />
                        </BarChart>
                      </ResponsiveContainer>
                    ) : (
                      <div className="accidents-chart__empty">
                        {t("statistics.noData")}
                      </div>
                    )}
                  </div>
                </section>
                {/* Crime list */}
                <section className="accidents-list" style={{ flex: 1 }}>
                  <h3 className="agent-detail-section-title accidents-list__title">
                    {t("statistics.crimeList")}
                    <span className="accidents-list__count">({latest.crimes.length})</span>
                  </h3>
                  <div className="accidents-list__body">
                    {latest.crimes.length > 0 ? (
                      <table className="accidents-table">
                        <thead>
                          <tr>
                            <th>{t("statistics.columnBuilding")}</th>
                            <th>{t("statistics.columnType")}</th>
                          </tr>
                        </thead>
                        <tbody>
                          {latest.crimes.map((item) => (
                            <tr key={`crime-${item.id}`}>
                              <td className="accidents-table__cell accidents-table__cell--name">
                                <button
                                  type="button"
                                  className="entity-link"
                                  onClick={() => openAgentDetail(item.id)}
                                >
                                  {item.name || `#${item.id}`}
                                </button>
                              </td>
                              <td className="accidents-table__cell accidents-table__cell--muted">
                                {agentVariantName(item.variant)}
                              </td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    ) : (
                      <div className="accidents-list__empty">
                        {t("statistics.noCrimesThisEpoch")}
                      </div>
                    )}
                  </div>
                </section>
              </div>
              {/* Right half: police station list */}
              <div className="accidents-tab-split__right">
                {renderStationTable(data.police_stations, t("statistics.policeStationsTitle"))}
              </div>
            </div>
          )}

          {activeSubTab === "collapse" && (
            <div className="accidents-tab-split">
              {/* Left half */}
              <div className="accidents-tab-split__left">
                {/* Collapse count history */}
                <section className="accidents-chart" style={{ flex: 1 }}>
                  <h3 className="agent-detail-section-title accidents-chart__title accidents-chart__title--death">
                    {t("statistics.collapseCountHistory")}
                  </h3>
                  <div className="accidents-chart__area">
                    {hasHistory ? (
                      <ResponsiveContainer width="100%" height="100%">
                        <BarChart data={history} margin={CHART_MARGIN}>
                          {renderAxesAndGrid()}
                          <Bar
                            dataKey="collapse_count"
                            name={t("statistics.summaryCollapse")}
                            fill={INCIDENT_COLORS.collapse}
                            radius={[2, 2, 0, 0]}
                          />
                        </BarChart>
                      </ResponsiveContainer>
                    ) : (
                      <div className="accidents-chart__empty">
                        {t("statistics.noData")}
                      </div>
                    )}
                  </div>
                </section>
                {/* Collapse list */}
                <section className="accidents-list" style={{ flex: 1 }}>
                  <h3 className="agent-detail-section-title accidents-list__title">
                    {t("statistics.collapseList")}
                    <span className="accidents-list__count">
                      ({latest.collapses.length})
                    </span>
                  </h3>
                  <div className="accidents-list__body">
                    {latest.collapses.length > 0 ? (
                      <table className="accidents-table">
                        <thead>
                          <tr>
                            <th>{t("statistics.columnTarget")}</th>
                            <th>{t("statistics.columnCause")}</th>
                            <th className="accidents-table__th--num">
                              {t("statistics.columnDeaths")}
                            </th>
                          </tr>
                        </thead>
                        <tbody>
                          {latest.collapses.map((item) => (
                            <tr key={`col-${item.is_path ? "p" : "a"}-${item.id}`}>
                              <td className="accidents-table__cell accidents-table__cell--name">
                                {item.is_path ? (
                                  <PathLink
                                    pathId={item.id}
                                    pathName={item.name || `#${item.id}`}
                                  />
                                ) : (
                                  <button
                                    type="button"
                                    className="entity-link"
                                    onClick={() => openAgentDetail(item.id)}
                                  >
                                    {item.name || `#${item.id}`}
                                  </button>
                                )}
                              </td>
                              <td className="accidents-table__cell">
                                {item.cause === "fire"
                                  ? t("statistics.collapseCauseFire")
                                  : t("statistics.collapseCauseAging")}
                              </td>
                              <td className="accidents-table__cell accidents-table__cell--num">
                                {item.death_count}
                              </td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    ) : (
                      <div className="accidents-list__empty">
                        {t("statistics.noCollapsesThisEpoch")}
                      </div>
                    )}
                  </div>
                </section>
              </div>
              {/* Right half: blank */}
              <div className="accidents-tab-split__right" />
            </div>
          )}
        </div>
      </div>
    </div>
  );
}
