/**
 * Funds meter in the cockpit of a diorama. The same balance meter as the budget's, fed by the diorama's own finances,
 * which have no budget plan. Click to open them.
 */
import { useCallback, useEffect, useState } from "react";
import { useTranslation } from "react-i18next";
import { BalanceMeter } from "../common/BalanceMeter";
import { fetchDioramaFinance, totalAmount, type DioramaFinance } from "./dioramaApi";
import "../hud/hud.css";

/** Tax rates and facilities change between turns, so poll like the budget meter. */
const POLL_INTERVAL_MS = 10_000;

/** Balance per turn as a share of income. Spending without income is a full deficit. */
function balanceRatio(finance: DioramaFinance): number {
  const income = totalAmount(finance.taxes);
  const costs = totalAmount(finance.costs);
  if (income > 0) return (income - costs) / income;
  return costs > 0 ? -Infinity : 0;
}

export function DioramaFundsMeter({ apiBaseUrl, epochExecuting, onOpen }: {
  apiBaseUrl: string;
  epochExecuting: boolean;
  onOpen: () => void;
}) {
  const { t } = useTranslation();
  const [finance, setFinance] = useState<DioramaFinance | null>(null);
  const refresh = useCallback(async (signal: AbortSignal) => {
    try {
      setFinance(await fetchDioramaFinance(apiBaseUrl, signal));
    } catch {
      // Keep the previous value on retrieval failure (including aborts) to avoid flicker.
    }
  }, [apiBaseUrl]);
  useEffect(() => {
    if (!apiBaseUrl || epochExecuting) return;
    const controller = new AbortController();
    void refresh(controller.signal);
    const timer = setInterval(() => void refresh(controller.signal), POLL_INTERVAL_MS);
    return () => {
      controller.abort();
      clearInterval(timer);
    };
  }, [apiBaseUrl, epochExecuting, refresh]);

  return (
    <button type="button" id="budget" className="hud-mini-meter" onClick={onOpen} title={t("windowType.diorama_finance")}>
      <span className="hud-mini-meter__label">{t("taskbar.budgetMeterLabel")}</span>
      <div className="hud-mini-meter__bar">
        {finance ? <BalanceMeter value={balanceRatio(finance)} /> : <span className="hud-mini-meter__placeholder">—</span>}
      </div>
    </button>
  );
}
