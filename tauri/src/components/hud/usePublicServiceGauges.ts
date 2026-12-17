/**
 * Public service adequacy shared by the cockpit meter (`PublicServiceGauges`) and the display tray's missing-facility
 * card. Each HUD window is a separate WebView and fetches on its own.
 *
 * Electricity and water are capped at the smaller of service and high-voltage goods capacity
 * (`getPublicServiceCapacity`). Trade is the busier direction's handling over the total capacity of active trade hubs,
 * matching each hub's utilization since imports and exports can each use the full capacity. It uses actual handling
 * because export demand is the whole domestic supply and always fills capacity. The support hub (VARIANT_IMPORT)
 * that every city starts with inside City Hall is excluded, so trade stays missing until the city has a hub of its own.
 *
 * The cockpit meter checks active capacity (`isSupplyMissing`), while the missing-facility card counts facilities under
 * construction as well (`isFacilityMissing`, updated per epoch).
 *
 * Poll at a longer interval, pause during simulation, and refetch on completion.
 */

import { useEffect, useState } from "react";

import { buildApiUrl, fetchApi } from "../../utils/api";
import { COCKPIT_PUBLIC_SERVICE_PRODUCTS } from "../../local-constants";
import { STATUS_ACTIVE, STATUS_CONSTRUCTING, VARIANT_IMPORT } from "../../constants";
import type { PublicServiceSupply, PublicServiceSupplyData } from "../../types";
import type { LogisticsData, LogisticsHub } from "../budget/LogisticsPane";
import { getPublicServiceCapacity, hasPublicServiceFacility } from "../budget/publicServiceInfrastructure";

/** Backend polling interval in milliseconds. A longer interval suffices since supply and demand change only per epoch. */
const POLL_INTERVAL_MS = 30_000;

export const TRADE_GAUGE = "trade";

export type SupplyGauge = {
  /** Product ID of a public service (`COCKPIT_PUBLIC_SERVICE_PRODUCTS`), or `TRADE_GAUGE`. */
  id: number | typeof TRADE_GAUGE;
  /** Service demand, or trade handling. null before retrieval. */
  load: number | null;
  capacity: number;
  /** Whether an active or constructing facility exists for this gauge (planned-only facilities excluded). */
  hasFacility: boolean;
  freeSupply?: boolean;
};

type TradeTotals = { capacity: number; handling: number; hasFacility: boolean };

export function sumTrade(hubs: LogisticsHub[]): TradeTotals {
  const own = hubs.filter((hub) => hub.variant !== VARIANT_IMPORT);
  const active = own.filter((hub) => hub.status === STATUS_ACTIVE);
  const sum = (key: "capacity" | "import_handled" | "export_handled") =>
    active.reduce((total, hub) => total + hub[key], 0);
  return {
    capacity: sum("capacity"),
    handling: Math.max(sum("import_handled"), sum("export_handled")),
    hasFacility: own.some((hub) => hub.status === STATUS_ACTIVE || hub.status === STATUS_CONSTRUCTING),
  };
}

/** Zero active capacity means the city cannot supply it yet (cockpit meter cross). Never missing before retrieval. */
export function isSupplyMissing({ load, capacity }: SupplyGauge): boolean {
  return load !== null && capacity <= 0;
}

/** 無限・無料供給で不足分が補われる品目は、施設がなくても建設を促さない。 */
export function isFacilityMissing({ load, hasFacility, freeSupply }: SupplyGauge): boolean {
  return load !== null && !freeSupply && !hasFacility;
}

/** Gauges in meter order: the public services, then trade. */
export function usePublicServiceGauges(apiBaseUrl: string, epochExecuting: boolean): SupplyGauge[] {
  const [supplies, setSupplies] = useState<Record<number, PublicServiceSupply>>({});
  const [trade, setTrade] = useState<TradeTotals | null>(null);

  useEffect(() => {
    if (!apiBaseUrl || epochExecuting) return;
    const controller = new AbortController();
    let cancelled = false;

    async function refresh() {
      try {
        const [supplyRes, logisticsRes] = await Promise.all([
          fetchApi<PublicServiceSupplyData>(
            buildApiUrl(apiBaseUrl, "/api/v1/city/public-service-supply"),
            { signal: controller.signal },
          ),
          fetchApi<LogisticsData>(buildApiUrl(apiBaseUrl, "/api/v1/stats/logistics"), { signal: controller.signal }),
        ]);
        if (cancelled) return;
        const map: Record<number, PublicServiceSupply> = {};
        for (const row of supplyRes.services) {
          map[row.product_id] = row;
        }
        setSupplies(map);
        setTrade(sumTrade(logisticsRes.hubs));
      } catch {
        // Keep the previous value on retrieval failure (including aborts) to avoid flicker, as in ScoreMiniMeter.
      }
    }

    void refresh();
    const timer = setInterval(() => void refresh(), POLL_INTERVAL_MS);
    return () => {
      cancelled = true;
      controller.abort();
      clearInterval(timer);
    };
  }, [apiBaseUrl, epochExecuting]);

  return [
    ...COCKPIT_PUBLIC_SERVICE_PRODUCTS.map((id) => ({
      id,
      load: supplies[id]?.demand ?? null,
      capacity: getPublicServiceCapacity(id, supplies),
      hasFacility: hasPublicServiceFacility(id, supplies),
      freeSupply: supplies[id]?.free_supply,
    })),
    {
      id: TRADE_GAUGE,
      load: trade?.handling ?? null,
      capacity: trade?.capacity ?? 0,
      hasFacility: trade?.hasFacility ?? false,
    },
  ];
}
