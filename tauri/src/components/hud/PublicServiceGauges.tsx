/**
 * Public service adequacy meter (persistent in the cockpit).
 * One bar each for electricity and water, filling service demand upward in green against the capacity from
 * `usePublicServiceGauges`. High-voltage goods are converted to service units there; do not use their actual
 * production or demand. Demand above capacity appears as a full bar, with the ratio in the tooltip.
 * The trade bar fills trade hub handling against hub capacity in the same way.
 * Every bar turns orange above 75% of capacity, and red with the alert icon's pulse above 90%.
 * Use equal heights since absolute quantities with different units cannot be compared.
 * A cross replaces the bar while the city has no active facility able to supply it (`isSupplyMissing`); the display
 * tray hides its missing-facility card once an active or constructing facility exists (`isFacilityMissing`).
 * A diorama has no trade, so its cockpit leaves out the trade bar (`trade`).
 * The whole widget is a button opening public facilities, whose logistics tab lists the trade hubs.
 */

import { useTranslation } from "react-i18next";

import { PRODUCT_ELECTRICITY, PRODUCT_WATER_SUPPLY } from "../../constants";
import { TRADE_GAUGE, isSupplyMissing, usePublicServiceGauges, type SupplyGauge } from "./usePublicServiceGauges";
import "./PublicServiceGauges.css";

/** Lightning, droplet, and cargo ship paths, within a 16×16 view box */
const ICON_PATHS = {
  bolt: "M9.5 1 3.5 9.5h3.2L6 15l6.2-8.8H8.9L9.5 1Z",
  drop: "M8 1.5c3 3.6 4.6 6.1 4.6 8.1a4.6 4.6 0 1 1-9.2 0c0-2 1.6-4.5 4.6-8.1Z",
  ship: "M6.2 2.5h3.6v3H6.2v-3ZM4 6h3.5v3H4V6Zm4.5 0H12v3H8.5V6ZM1.5 9.5h13l-2.2 4H3.7l-2.2-4Z",
} as const;

type GaugeIcon = keyof typeof ICON_PATHS;

/** Icon geometry by gauge ID. */
const GAUGE_ICON_SHAPE: Record<SupplyGauge["id"], GaugeIcon> = {
  [PRODUCT_ELECTRICITY]: "bolt",
  [PRODUCT_WATER_SUPPLY]: "drop",
  [TRADE_GAUGE]: "ship",
};

/** Load / capacity ratios above which a bar turns orange, and red with blinking. */
const HIGH_LOAD_RATIO = 0.75;
const CRITICAL_LOAD_RATIO = 0.9;

/** One bar filled by load / capacity. Load is null before retrieval, leaving an unfilled bar outline. */
function GaugeColumn({ label, gauge, icon }: { label: string; gauge: SupplyGauge; icon: GaugeIcon }) {
  const { load, capacity } = gauge;
  const missing = isSupplyMissing(gauge);
  const ratio = load !== null && capacity > 0 ? load / capacity : 0;
  const levelClass = ratio > CRITICAL_LOAD_RATIO ? " psg-track--critical" : ratio > HIGH_LOAD_RATIO ? " psg-track--high" : "";
  return (
    <span className="psg-col" title={load !== null && !missing ? `${label} ${Math.round(ratio * 100)}%` : label}>
      <span className={`psg-track${levelClass}`}>
        {missing ? (
          <svg className="psg-missing" viewBox="0 0 16 16" aria-hidden="true" focusable="false">
            <path d="M3.5 3.5 12.5 12.5M12.5 3.5 3.5 12.5" />
          </svg>
        ) : (
          <span className="psg-fill" style={{ height: `${Math.min(ratio, 1) * 100}%` }} />
        )}
      </span>
      <svg className="psg-icon" viewBox="0 0 16 16" aria-hidden="true" focusable="false">
        <path d={ICON_PATHS[icon]} />
      </svg>
    </span>
  );
}

export function PublicServiceGauges({
  apiBaseUrl,
  epochExecuting,
  trade = true,
  onOpen,
}: {
  apiBaseUrl: string;
  epochExecuting: boolean;
  trade?: boolean;
  onOpen: () => void;
}) {
  const { t } = useTranslation();
  const gauges = usePublicServiceGauges(apiBaseUrl, epochExecuting);

  return (
    <button
      type="button"
      className="psg"
      data-guide="hud.publicServices"
      title={t("publicServiceGauge.tooltip")}
      onClick={onOpen}
    >
      {gauges.filter((gauge) => trade || gauge.id !== TRADE_GAUGE).map((gauge) => (
        <GaugeColumn
          key={gauge.id}
          label={t(gauge.id === TRADE_GAUGE ? "publicServiceGauge.trade" : `publicServiceGauge.services.${gauge.id}`)}
          gauge={gauge}
          icon={GAUGE_ICON_SHAPE[gauge.id] ?? "bolt"}
        />
      ))}
    </button>
  );
}
