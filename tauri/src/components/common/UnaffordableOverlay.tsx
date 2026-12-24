/**
 * Frame overlaying an insufficient-funds badge
 *
 * Overlays "Insufficient funds: <required funds>" on currently unaffordable variant cards in construction lists.
 * BuildingVariantCard / PathVariantCard are reused in lists and construction summaries, so keep
 * list-only display in this outer frame. Card disabled state communicates unavailability;
 * this frame does not intercept clicks.
 */

import type { ReactNode } from "react";
import { useTranslation } from "react-i18next";
import { resolveIntlLocale } from "../../utils/locale";
import { formatCompactAmount } from "../../utils/money";
import "./UnaffordableOverlay.css";

type UnaffordableOverlayProps = {
  /** Overlay the badge only when true. */
  unaffordable: boolean;
  /** Funds needed before the variant becomes selectable (reference cost from useVariantAffordability). */
  requiredFunds: number;
  children: ReactNode;
};

export function UnaffordableOverlay({ unaffordable, requiredFunds, children }: UnaffordableOverlayProps) {
  const { t, i18n } = useTranslation();
  return (
    <div className="unaffordable-overlay">
      {children}
      {unaffordable && (
        <div className="unaffordable-overlay__veil">
          <span className="unaffordable-overlay__label">
            {`${t("construction.variantUnaffordable")}: ${formatCompactAmount(requiredFunds, resolveIntlLocale(i18n.language), true)}`}
          </span>
        </div>
      )}
    </div>
  );
}
