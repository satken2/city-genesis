/**
 * Logarithmic meter of how many times the next epoch's spending the city's funds cover (0.1 to 100). Shared by the
 * cockpit, which shows only the bar notched at 1 and 10, and the budget window, which adds the scale. The bar is
 * green, turning orange below 10, and red below 1 with the alert icon's pulse.
 */

import { useTranslation } from "react-i18next";
import { FUNDS_RATIO_MAX, FUNDS_RATIO_MIN, fundsRatioPosition } from "../../utils/budgetForecast";
import { resolveIntlLocale } from "../../utils/locale";
import "./FundsRatioMeter.css";

/** Powers of ten from the left end to the right end. */
const MAJOR_TICKS = [0.1, 1, 10, 100];
const MINOR_TICKS = MAJOR_TICKS.slice(0, -1).flatMap((major) => [2, 3, 4, 5, 6, 7, 8, 9].map((n) => n * major));

/** Below 1 the funds cannot cover the next epoch's spending; below 10 they are running low. */
const SHORT_RATIO = 1;
const LOW_RATIO = 10;

const left = (ratio: number) => ({ left: `${fundsRatioPosition(ratio) * 100}%` });

/** A null ratio (before retrieval) leaves the bar empty. */
export function FundsRatioMeter({ ratio, scale = false }: { ratio: number | null; scale?: boolean }) {
  const { t, i18n } = useTranslation();
  const locale = resolveIntlLocale(i18n.language);
  const levelClass = ratio === null || ratio >= LOW_RATIO ? "" : ratio < SHORT_RATIO ? " funds-ratio--short" : " funds-ratio--low";
  return (
    <div className={`funds-ratio${scale ? " funds-ratio--scale" : ""}${levelClass}`}>
      <div className="funds-ratio__bar">
        <div className="funds-ratio__fill" style={{ width: `${ratio === null ? 0 : fundsRatioPosition(ratio) * 100}%` }} />
        {MAJOR_TICKS.slice(1, -1).map((tick) => <span key={tick} className="funds-ratio__notch" style={left(tick)} />)}
      </div>
      {scale && (
        <div className="funds-ratio__scale" aria-hidden="true">
          {MINOR_TICKS.map((tick) => <span key={tick} className="funds-ratio__tick" style={left(tick)} />)}
          {MAJOR_TICKS.map((tick) => (
            <span key={tick}>
              <span className="funds-ratio__tick funds-ratio__tick--major" style={left(tick)} />
              <span
                className="funds-ratio__label"
                data-end={tick === FUNDS_RATIO_MIN ? "min" : tick === FUNDS_RATIO_MAX ? "max" : undefined}
                style={left(tick)}
              >
                {t("budget.fundsRatioValue", { n: tick.toLocaleString(locale) })}
              </span>
            </span>
          ))}
        </div>
      )}
    </div>
  );
}
