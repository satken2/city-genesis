/**
 * Horizontal summary card showing the city's current cash balance and latest period revenue.
 *
 * Placed under construction cost sections in construction panels (roads, buildings, earthworks) so players
 * can gauge costs against the city's reserves and income.
 * - Normal/scenario/tutorial cities read current_reserves and total_revenue from GET /api/v1/city/budgets.
 * - Diorama cities read funds and tax totals from GET /api/v1/diorama/finance.
 * - Revenue label switches between monthly (30-day epochs) and weekly (7-day epochs) via useEpochPeriodUnit.
 * - Refetches on mount, on epoch completion (epoch:executing with executing=false), and when refreshKey changes.
 */

import { useEffect, useState } from "react";
import { useTranslation } from "react-i18next";
import { getCurrentWindow } from "@tauri-apps/api/window";
import { PLAY_MODE_DIORAMA } from "../../constants";
import { useEpochPeriodUnit } from "../../hooks/useEpochPeriodUnit";
import { usePlayMode } from "../../hooks/usePlayMode";
import { buildApiUrl, fetchApi } from "../../utils/api";
import { fetchDioramaFinance, totalAmount } from "../diorama/dioramaApi";
import { Money } from "./Money";
import "./CityFundsCard.css";

type BudgetsSummary = {
  current_reserves?: number;
  total_revenue?: Record<string, number>;
};

type CityFundsSummary = {
  balance: number;
  revenue: number;
};

type CityFundsCardProps = {
  apiBaseUrl: string;
  /** Increment to refetch after an order changes city cash while the panel stays open. */
  refreshKey?: number;
  className?: string;
};

export function CityFundsCard({ apiBaseUrl, refreshKey = 0, className }: CityFundsCardProps) {
  const { t } = useTranslation();
  const playMode = usePlayMode(apiBaseUrl);
  const periodUnit = useEpochPeriodUnit(apiBaseUrl);
  const diorama = playMode === PLAY_MODE_DIORAMA;
  const [funds, setFunds] = useState<CityFundsSummary | null>(null);
  const [epochTick, setEpochTick] = useState(0);

  useEffect(() => {
    let disposed = false;
    let unlisten: (() => void) | undefined;
    getCurrentWindow()
      .listen<{ executing: boolean }>("epoch:executing", (event) => {
        if (!event.payload.executing) setEpochTick((n) => n + 1);
      })
      .then((fn) => {
        if (disposed) fn();
        else unlisten = fn;
      })
      .catch(() => {});
    return () => {
      disposed = true;
      unlisten?.();
    };
  }, []);

  useEffect(() => {
    if (!apiBaseUrl) {
      setFunds(null);
      return;
    }
    const controller = new AbortController();
    const request = diorama
      ? fetchDioramaFinance(apiBaseUrl, controller.signal).then((res) => ({
          balance: res.funds,
          revenue: totalAmount(res.taxes),
        }))
      : fetchApi<BudgetsSummary>(buildApiUrl(apiBaseUrl, "/api/v1/city/budgets"), {
          signal: controller.signal,
        }).then((res) => ({
          balance: res.current_reserves ?? 0,
          revenue: Object.values(res.total_revenue ?? {}).reduce((sum, v) => sum + v, 0),
        }));

    request
      .then((summary) => {
        if (!controller.signal.aborted) setFunds(summary);
      })
      .catch((err: unknown) => {
        if (!controller.signal.aborted) {
          console.error("[CityFundsCard] Failed to fetch city funds:", err);
        }
      });

    return () => controller.abort();
  }, [apiBaseUrl, diorama, refreshKey, epochTick]);

  return (
    <dl className={className ? `city-funds-card ${className}` : "city-funds-card"}>
      <div className="city-funds-card__item">
        <dt className="city-funds-card__label">{t("construction.cityFunds.balance")}</dt>
        <dd className="city-funds-card__value">
          {funds ? <Money value={funds.balance} unit /> : "—"}
        </dd>
      </div>
      <div className="city-funds-card__item">
        <dt className="city-funds-card__label">
          {t("construction.cityFunds.revenue", { context: periodUnit })}
        </dt>
        <dd className="city-funds-card__value">
          {funds ? <Money value={funds.revenue} unit /> : "—"}
        </dd>
      </div>
    </dl>
  );
}
