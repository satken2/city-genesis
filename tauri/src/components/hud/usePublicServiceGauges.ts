/**
 * Public service adequacy shared by the cockpit meter (`PublicServiceGauges`) and the display tray's missing-facility
 * cards, so that the meter's cross and the cards always agree. Each HUD window is a separate WebView and fetches on
 * its own.
 *
 * Electricity and water are capped at the smaller of service and high-voltage goods capacity
 * (`getPublicServiceCapacity`). Trade is the busier direction's handling over the total capacity of active trade hubs,
 * matching each hub's utilization since imports and exports can each use the full capacity. It uses actual handling
 * because export demand is the whole domestic supply and always fills capacity. The support hub (VARIANT_IMPORT)
 * that every city starts with inside City Hall is excluded, so trade stays missing until the city has a hub of its own.
 *
 * Poll at a longer interval, pause during simulation, and refetch on completion.
 */

import { useEffect, useState } from "react";

import { buildApiUrl, fetchApi } from "../../utils/api";
import { COCKPIT_PUBLIC_SERVICE_PRODUCTS } from "../../local-constants";
import { STATUS_ACTIVE, VARIANT_IMPORT } from "../../constants";
import type { PublicServiceSupply, PublicServiceSupplyData } from "../../types";
import type { LogisticsData, LogisticsHub } from "../budget/LogisticsPane";
import { getPublicServiceCapacity } from "../budget/publicServiceInfrastructure";

/** Backend polling interval in milliseconds. A longer interval suffices since supply and demand change only per epoch. */
const POLL_INTERVAL_MS = 30_000;

export const TRADE_GAUGE = "trade";

export type SupplyGauge = {
  /** Product ID of a public service (`COCKPIT_PUBLIC_SERVICE_PRODUCTS`), or `TRADE_GAUGE`. */
  id: number | typeof TRADE_GAUGE;
  /** Service demand, or trade handling. null before retrieval. */
  load: number | null;
  capacity: number;
};

type TradeTotals = { capacity: number; handling: number };

function sumTrade(hubs: LogisticsHub[]): TradeTotals {
  const counted = hubs.filter((hub) => hub.status === STATUS_ACTIVE && hub.variant !== VARIANT_IMPORT);
  const sum = (key: "capacity" | "import_handled" | "export_handled") =>
    counted.reduce((total, hub) => total + hub[key], 0);
  return { capacity: sum("capacity"), handling: Math.max(sum("import_handled"), sum("export_handled")) };
}

/** Zero capacity means the city has no facility able to supply it yet. Never missing before retrieval. */
export function isSupplyMissing({ load, capacity }: SupplyGauge): boolean {
  return load !== null && capacity <= 0;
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
    })),
    { id: TRADE_GAUGE, load: trade?.handling ?? null, capacity: trade?.capacity ?? 0 },
  ];
}
