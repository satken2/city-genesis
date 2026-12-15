import { useEffect, useState } from "react";
import type { AgentData } from "../types";
import { buildApiUrl, fetchApi } from "../utils/api";

export type BuildingConstructionEstimate = {
  estimated_construction_cost: number | null;
  standard_construction_cost: number | null;
  estimated_duration_days: number | null;
};

/**
 * Standard construction cost and duration for a building agent's variant, parcel, and floors
 * (POST /api/v1/buildings/construction-cost). The estimate assumes the default building coverage ratio,
 * so it is a reference value rather than the agent's actual schedule.
 */
export function useBuildingConstructionEstimate(
  agent: AgentData,
  apiBaseUrl: string,
  refreshKey: number,
): { estimate: BuildingConstructionEstimate | null; loading: boolean } {
  const [estimate, setEstimate] = useState<BuildingConstructionEstimate | null>(null);
  const [loading, setLoading] = useState(false);

  useEffect(() => {
    if (agent.variant == null || agent.parcel_id == null || agent.floors == null) {
      return;
    }
    const controller = new AbortController();
    setLoading(true);

    const url = buildApiUrl(apiBaseUrl, "/api/v1/buildings/construction-cost");
    fetchApi<BuildingConstructionEstimate>(url, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({
        variant: agent.variant,
        parcel_id: agent.parcel_id,
        floors: agent.floors,
        construction_ratio: 0.6, // Default building coverage ratio.
      }),
      signal: controller.signal,
    })
      .then((data) => {
        if (!controller.signal.aborted) {
          setEstimate({
            estimated_construction_cost: data.estimated_construction_cost ?? null,
            standard_construction_cost: data.standard_construction_cost ?? null,
            estimated_duration_days: data.estimated_duration_days ?? null,
          });
        }
      })
      .catch((err) => {
        if (!controller.signal.aborted) {
          console.error("Failed to fetch building construction cost:", err);
        }
      })
      .finally(() => {
        if (!controller.signal.aborted) {
          setLoading(false);
        }
      });

    return () => controller.abort();
  }, [agent.variant, agent.parcel_id, agent.floors, apiBaseUrl, refreshKey]);

  return { estimate, loading };
}
