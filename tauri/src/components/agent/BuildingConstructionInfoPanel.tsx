/**
 * Building construction information component
 *
 * Displayed in the construction tab when the construction sign is not shown (demolishing buildings, non-building agents, etc.).
 * Shows estimated construction cost and time. Building area, height, and floor area are left to the
 * construction sign and the building info tab.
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
