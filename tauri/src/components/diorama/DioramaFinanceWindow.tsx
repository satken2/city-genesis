/**
 * City finances of a diorama: cash, taxes with adjustable rates, and what facilities and works cost each turn. Costs
 * follow the size of the facilities alone, so there is no budget to allocate.
 */
import { useCallback, useEffect, useState } from "react";
import { useTranslation } from "react-i18next";
import { LEDGER_BUSINESS_TAX, LEDGER_CONSUMPTION_TAX, LEDGER_INCOME_TAX } from "../../constants";
import { useMasterData } from "../../contexts/MasterDataContext";
import { useAutoSave } from "../../hooks/useAutoSave";
import { useEpochExecuting } from "../../hooks/useEpochExecuting";
import { describeError } from "../../utils/errors";
import { showNotification } from "../../utils/notification";
import { Money } from "../common/Money";
import { fetchDioramaFinance, saveDioramaTaxRates, totalAmount, type DioramaFinance } from "./dioramaApi";
import "./DioramaFinanceWindow.css";

const TAX_LABELS: Record<number, string> = {
  [LEDGER_INCOME_TAX]: "tax.incomeTax",
  [LEDGER_CONSUMPTION_TAX]: "tax.consumptionTax",
  [LEDGER_BUSINESS_TAX]: "tax.businessTax",
};
/** Highest rate on the slider, as a percentage. */
const MAX_RATE = 30;

type Rates = Record<number, number>;
const sameRates = (a: Rates, b: Rates) => Object.keys(a).every((key) => a[Number(key)] === b[Number(key)]);

export function DioramaFinanceWindow({ apiBaseUrl }: { apiBaseUrl: string }) {
  const { t } = useTranslation();
  const master = useMasterData();
  const [finance, setFinance] = useState<DioramaFinance | null>(null);
  const [rates, setRates] = useState<Rates>({});

  const { reset, update, commit } = useAutoSave<Rates>(useCallback(async (next) => {
    try {
      setFinance(await saveDioramaTaxRates(apiBaseUrl, next));
    } catch (error) {
      void showNotification({ message: describeError(error), durationMs: 4000 }).catch(console.error);
      throw error;
    }
  }, [apiBaseUrl]), sameRates);

  const refresh = useCallback(async (signal?: AbortSignal) => {
    try {
      const next = await fetchDioramaFinance(apiBaseUrl, signal);
      const saved = Object.fromEntries(next.taxes.map((tax) => [tax.category, tax.rate]));
      setFinance(next);
      setRates(saved);
      reset(saved);
    } catch (error) {
      if (!signal?.aborted) console.error("failed to load the diorama finances", error);
    }
  }, [apiBaseUrl, reset]);
  const executing = useEpochExecuting(() => void refresh());
  useEffect(() => {
    const controller = new AbortController();
    void refresh(controller.signal);
    return () => controller.abort();
  }, [refresh]);

  if (!finance) return <div className="diorama-finance">{t("common.loading")}</div>;

  const income = totalAmount(finance.taxes);
  const costs = totalAmount(finance.costs);
  const changeRate = (category: number, percent: number) => {
    const next = { ...rates, [category]: percent / 100 };
    setRates(next);
    update(next);
  };

  return (
    <div className="diorama-finance">
      <dl className="diorama-finance__summary">
        <div><dt>{t("budget.reservesCardTitle")}</dt><dd><Money value={finance.funds} /></dd></div>
        <div><dt>{t("budget.balanceNet")}</dt><dd><Money value={income - costs} /></dd></div>
      </dl>
      <section>
        <h3 className="agent-detail-section-title">{t("agent.revenues")}</h3>
        <ul className="diorama-finance__rows">
          {finance.taxes.map(({ category, amount }) => (
            <li key={category} className="diorama-finance__tax">
              <span>{t(TAX_LABELS[category])}</span>
              <input
                type="range"
                min={0}
                max={MAX_RATE}
                step={0.5}
                aria-label={t(TAX_LABELS[category])}
                value={(rates[category] ?? 0) * 100}
                disabled={executing}
                onChange={(event) => changeRate(category, event.currentTarget.valueAsNumber)}
                onPointerUp={commit}
                onBlur={commit}
              />
              <span className="diorama-finance__rate">{`${((rates[category] ?? 0) * 100).toFixed(1)}${t("tax.unit")}`}</span>
              <span className="diorama-finance__amount"><Money value={amount} /></span>
            </li>
          ))}
        </ul>
      </section>
      <section>
        <h3 className="agent-detail-section-title">{t("agent.expenses")}</h3>
        <ul className="diorama-finance__rows">
          {finance.costs.map(({ category, amount }) => (
            <li key={category} className="diorama-finance__cost">
              <span>{master?.budget_categories[category]?.display_name}</span>
              <span className="diorama-finance__amount"><Money value={amount} /></span>
            </li>
          ))}
        </ul>
      </section>
    </div>
  );
}
