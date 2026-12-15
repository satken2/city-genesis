/**
 * Building construction information component
 *
 * Displayed in the detail panel for planned, under-construction, or demolishing agents, etc.
 * Shows building footprint area, height, total floor area, estimated construction cost and time.
 * During construction/demolition, also fetches cost per epoch and remaining epochs.
 * Uses ConstructionInfoCard, shared with path details, for the actual display.
 */

import { useTranslation } from "react-i18next";
import type { AgentData } from "../../types";
import { useBuildingConstructionEstimate } from "../../hooks/useBuildingConstructionEstimate";
import { useConstructionBudgetRow } from "../../hooks/useConstructionBudgetRow";
import { ConstructionInfoCard } from "../common/ConstructionInfoCard";
import {
  STATUS_CONSTRUCTING,
  STATUS_DEMOLISHING,
} from "../../constants";

type BuildingConstructionInfoPanelProps = {
  agent: AgentData;
  apiBaseUrl: string;
  refreshKey: number;
};

export function BuildingConstructionInfoPanel({
  agent,
  apiBaseUrl,
  refreshKey,
}: BuildingConstructionInfoPanelProps) {
  const { t } = useTranslation();
  const { estimate: costData, loading } = useBuildingConstructionEstimate(agent, apiBaseUrl, refreshKey);

  // Fetch cost per epoch and remaining construction time only during construction/demolition.
  const isCsOrDm = agent.status === STATUS_CONSTRUCTING || agent.status === STATUS_DEMOLISHING;
  const { costPerEpoch, remainingEpochs } = useConstructionBudgetRow(
    apiBaseUrl,
    "agent",
    agent.agent_id,
    isCsOrDm,
    refreshKey,
  );

  return (
    <section className="agent-detail-section">
      <ConstructionInfoCard
        title={t("construction.info")}
        buildingArea={agent.base_area ?? null}
        totalHeight={agent.height ?? null}
        totalFloorArea={agent.floor_area ?? null}
        estimatedCost={costData?.estimated_construction_cost ?? null}
        standardCost={costData?.standard_construction_cost ?? null}
        costRatioHelp={t("building_construction.costRatioHelp")}
        estimatedDurationDays={costData?.estimated_duration_days ?? null}
        isCostLoading={loading}
        perEpoch={
          isCsOrDm
            ? {
                costPerEpoch,
                remainingEpochs,
                isDemolishing: agent.status === STATUS_DEMOLISHING,
              }
            : undefined
        }
      />
    </section>
  );
}
