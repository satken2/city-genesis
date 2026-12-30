import { describeError } from "../../utils/errors";
/**
 * Agent detail panel
 *
 * Dedicated panel in the window_type="agent_detail" popup window.
 * Displays the agent header (icon, status, name) and basic information.
 * While a building is planned or under construction, a construction sign takes the place of the tabs.
 *
 * Navigation:
 * Agent links navigate to another agent within the same panel. The back button returns to
 * the previous agent. The entityHistory array manages history; its last entry is the current agent.
 *
 * Future extensions:
 * Type-specific details are intended below the basic information, according to agent.type and agent.is_bd.
 */
import { CONSTRUCTION_START_NEVER, PLAY_MODE_DIORAMA, PLAY_MODE_READ_ONLY, PLAY_MODE_SCENARIO } from "../../constants";


import { useEffect, useRef, useState, type MouseEvent } from "react";
import { useTranslation } from "react-i18next";
import { readingArrow, resolveIntlLocale } from "../../utils/locale";
import { invoke } from "@tauri-apps/api/core";
import type { AgentData, AgentResponse } from "../../types";
import {
  sendCameraFocus,
  sendBuildingRenamed,
  sendInteriorEnter,
  sendChangeState,
  sendEditConnectorShow,
  sendEditConnectorHide,
  sendObjectsCommitted,
} from "../../utils/ipc";
import {
  PRODUCT_EDUCATION,
  TYPE_BUILDING,
  TYPE_CITY,
  TYPE_HOUSEHOLD,
  VARIANT_HOUSEHOLD,
  VARIANT_TOURIST,
  BUILDING_HOUSE,
  BUILDING_APARTMENT,
  TYPE_TRADE,
  TYPE_STANDARD,
  STATUS_TEMPORARY,
  STATUS_ACTIVE,
  STATUS_PAUSED,
  STATUS_SCHEDULED_CONSTRUCTION,
  STATUS_CONSTRUCTING,
  STATUS_PENDING,
  STATUS_DEMOLISHING,
} from "../../constants";
import { buildApiUrl, fetchApi } from "../../utils/api";
import {
  buildingWarningMask,
  evaluateRoadAccessWarning,
  fetchSpatialWarnings,
  type AlertAction,
  type SpatialWarning,
} from "../../utils/agentAlerts";
import { usePlayMode } from "../../hooks/usePlayMode";
import { isCurrentWindowVisible, useEpochExecuting } from "../../hooks/useEpochExecuting";
import { useConstructionBudgetRow } from "../../hooks/useConstructionBudgetRow";
import { resolveAgentIcon } from "../../utils/agentIcon";
import { buildingGuideUrl } from "../../utils/guideSite";
import { useMasterData } from "../../contexts/MasterDataContext";
import { InfoHeader } from "../common/InfoHeader";
import { TagRow } from "../common/TagRow";
import { constructionWaitText, isConstructionStopped, isTaggable } from "../../utils/constructionTags";
import { SupplyChainSection } from "../supply/SupplyChainSection";
import { supportsSupplyGraph } from "../supply/supplyGraph";
import { useSupplyGraph } from "../../hooks/useSupplyGraph";
import { AgentAlertsPanel } from "./AgentAlertsPanel";
import { AgentBasicInfoPanel } from "./AgentBasicInfoPanel";
import { BuildingInfo } from "./BuildingInfo";
import { BuildingInfoPanel } from "./BuildingInfoPanel";
import { ParkingInfoPanel } from "./ParkingInfoPanel";
import { HouseholdDemandPanel } from "./HouseholdDemandPanel";
import { HouseholdInfoPanel } from "./HouseholdInfoPanel";
import { DemandInfoPanel } from "./DemandInfoPanel";
import { SupplyInfoPanel } from "./SupplyInfoPanel";
import { CargoInfoPanel } from "./CargoInfoPanel";
import { InfraConnectionPanel } from "./InfraConnectionPanel";
import { EducationTabPanel } from "./EducationTabPanel";
import { EmploymentInfoPanel } from "./EmploymentInfoPanel";
import { AgentOperationPanel } from "./AgentOperationPanel";
import { PublicFacilityPanel } from "./PublicFacilityPanel";
import { BuildingConstructionInfoPanel } from "./BuildingConstructionInfoPanel";
import { ConstructionSign } from "./constructionSign/ConstructionSign";
import { GradingConstructionInfoPanel } from "../grading/GradingConstructionInfoPanel";
import { isGradingVariant } from "../grading/grading";
import "./AgentDetailPanel.css";
// Import explicitly to reuse icon buttons (.operation-panel / .operation-btn).
import "./AgentOperationPanel.css";
import { playSound } from "../../utils/playSound";
import { requestConfirm } from "../../utils/confirmDialog";
import notificationSound from "../../assets/sounds/notification.mp3";
import okSound from "../../assets/sounds/ok.mp3";
import rocketIcon from "../../assets/images/ui/rocket.png";
import { useHintbarText } from "../../utils/hintbar";

/**
 * Relocation button icon (arrows in four directions). Drawn as our own SVG rather than an external
 * asset to avoid adding asset credits. Its currentColor fill follows the button text color.
 */
function RelocateIcon() {
  return (
    <svg viewBox="0 0 24 24" aria-hidden="true" focusable="false">
      <path
        d="M12 2 L15.5 5.5 H13 V11 H18.5 V8.5 L22 12 L18.5 15.5 V13 H13 V18.5 H15.5 L12 22 L8.5 18.5 H11 V13 H5.5 V15.5 L2 12 L5.5 8.5 V11 H11 V5.5 H8.5 Z"
        fill="currentColor"
      />
    </svg>
  );
}

/**
 * Enter-room button icon (arrow entering an open doorway). Drawn as our own SVG to avoid adding asset credits.
 */
function EnterRoomIcon() {
  return (
    <svg className="rtl-mirror" viewBox="0 0 24 24" aria-hidden="true" focusable="false">
      <path
        d="M11 3 H19 A1 1 0 0 1 20 4 V20 A1 1 0 0 1 19 21 H11 V19 H18 V5 H11 Z M2 11 H11.5 V8 L16 12 L11.5 16 V13 H2 Z"
        fill="currentColor"
      />
    </svg>
  );
}

const SWITCHABLE_VARIANT_STATUSES = new Set([
  STATUS_TEMPORARY,
  STATUS_PENDING,
  STATUS_SCHEDULED_CONSTRUCTION,
  STATUS_CONSTRUCTING,
  STATUS_ACTIVE,
  STATUS_PAUSED,
]);

type AgentDetailPanelProps = {
  apiBaseUrl: string;
  pathTemplate: string;
  initialEntityId: string;
  onEntityChange?: (id: string) => void;
  /** 建物確定直後の自動表示では確定音と重ならないよう開始音を抑止する。 */
  silentOpen?: boolean;
};

export function AgentDetailPanel({
  apiBaseUrl,
  pathTemplate,
  initialEntityId,
  onEntityChange,
  silentOpen = false,
}: AgentDetailPanelProps) {
  const { t, i18n } = useTranslation();
  useHintbarText(t("hint.agentDetail"));
  const masterData = useMasterData();
  const playMode = usePlayMode(apiBaseUrl);
  const scenarioMode = playMode === PLAY_MODE_SCENARIO;
  // Private buildings of a diorama keep no accounts, stock, or payroll, and the city cannot buy them.
  const diorama = playMode === PLAY_MODE_DIORAMA;
  const [entityHistory, setEntityHistory] = useState<string[]>([
    initialEntityId,
  ]);
  const [agentData, setAgentData] = useState<AgentData | null>(null);
  const [spatialWarnings, setSpatialWarnings] = useState<SpatialWarning[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [refreshKey, setRefreshKey] = useState(0);
  const epochExecuting = useEpochExecuting(() => setRefreshKey((k) => k + 1));
  const canEdit = playMode !== PLAY_MODE_READ_ONLY && !epochExecuting;
  const [activeTab, setActiveTab] = useState<string>("basic");
  const [utilizationTarget, setUtilizationTarget] = useState<number>(100);
  const [statusSaving, setStatusSaving] = useState(false);
  const [variantSaving, setVariantSaving] = useState(false);
  const [enteringRoom, setEnteringRoom] = useState(false);
  const [homeId, setHomeId] = useState<number | null>(null);
  const mountedRef = useRef(true);

  useEffect(() => {
    mountedRef.current = true;
    return () => {
      mountedRef.current = false;
    };
  }, []);

  const currentEntityId = entityHistory[entityHistory.length - 1];
  // 建物から入居者へ移動してもウィンドウの初期IDは変わらないため、履歴上の表示先を伝える。
  useEffect(() => { onEntityChange?.(currentEntityId); }, [currentEntityId, onEntityChange]);
  const canGoBack = entityHistory.length > 1;
  const hasSupplyGraph = agentData?.agent_id === Number(currentEntityId) && supportsSupplyGraph(agentData, masterData);
  const supplyGraph = useSupplyGraph(apiBaseUrl, currentEntityId, hasSupplyGraph, refreshKey);

  // "Construction cost per epoch" and "remaining construction time (epochs)" for public buildings under construction.
  // (Cost and construction time calculations are centralized in get_budget_agents and fetched by a shared hook.)
  const { costPerEpoch: constructionCostPerEpoch, remainingEpochs } = useConstructionBudgetRow(
    apiBaseUrl,
    "agent",
    currentEntityId,
    Boolean(agentData?.public_facility) && agentData?.status === STATUS_CONSTRUCTING,
    refreshKey,
  );

  useEffect(() => {
    if (!silentOpen) playSound(notificationSound);
  }, [silentOpen]);

  useEffect(() => {
    if (agentData && agentData.utilization_target !== undefined) {
      setUtilizationTarget(Math.round(agentData.utilization_target * 100));
    } else {
      setUtilizationTarget(100);
    }
  }, [agentData]);

  // While the displayed facility has connector nodes (infra_node_id / depot_node_id),
  // highlight them in Unity and allow dragging them when editing is permitted.
  // During epoch execution or read-only mode, show read-only markers without entering edit mode.
  // Check window visibility so hidden pooled popups do not clobber another panel's markers.
  const highlightInfraNodeId = agentData?.infra_node_id ?? 0;
  const highlightDepotNodeId = agentData?.depot_node_id ?? 0;
  const highlightAgentId = agentData?.agent_id ?? 0;
  useEffect(() => {
    if (highlightInfraNodeId <= 0 && highlightDepotNodeId <= 0) return;
    let cancelled = false;
    let shown = false;
    void isCurrentWindowVisible().then((visible) => {
      if (cancelled || !visible) return;
      shown = true;
      void sendEditConnectorShow(highlightAgentId, highlightInfraNodeId, highlightDepotNodeId);
      if (canEdit) {
        void sendChangeState(
          "STATE_EDIT_CONNECTOR",
          {
            agent_id: highlightAgentId,
            infra_node_id: highlightInfraNodeId,
            depot_node_id: highlightDepotNodeId,
          },
          "agent_detail",
        );
      }
    });
    return () => {
      cancelled = true;
      if (shown) void sendEditConnectorHide();
    };
  }, [highlightAgentId, highlightInfraNodeId, highlightDepotNodeId, canEdit]);

  const handleUtilizationTargetChange = async () => {
    if (!agentData || !canEdit) return;
    const url = buildApiUrl(apiBaseUrl, pathTemplate, currentEntityId);
    try {
      const updated = await fetchApi<AgentResponse>(url, {
        method: "PATCH",
        headers: {
          "Content-Type": "application/json",
        },
        body: JSON.stringify({
          utilization_target: utilizationTarget / 100,
        }),
      });
      setAgentData(updated.economic_agent);
    } catch (err) {
      console.error("Failed to update utilization target:", err);
    }
  };

  /**
 * Rename the agent. Only city-managed public facilities can be renamed by the player;
 * private agents (businesses, households, etc.) cannot be renamed.
 */
  const handleNameSave = async (next: string) => {
    const url = buildApiUrl(apiBaseUrl, pathTemplate, currentEntityId);
    const updated = await fetchApi<AgentResponse>(url, {
      method: "PATCH",
      headers: {
        "Content-Type": "application/json",
      },
      body: JSON.stringify({ name: next }),
    });
    setAgentData(updated.economic_agent);
    // 保存済みの改名は通知に失敗しても次の都市同期で反映される。
    if (updated.economic_agent.is_bd) {
      await sendBuildingRenamed(updated.economic_agent.agent_id).catch(err =>
        console.error("Failed to notify Unity of building rename:", err));
    }
  };

  /** Agent details have no geometry, so focus on their parcel (the containing building's parcel for tenants). */
  const focusCamera = async (parcelId: number) => {
    const parcel = await fetchApi<{ polygon: number[][] }>(buildApiUrl(apiBaseUrl, `/api/v1/parcels/${parcelId}`));
    await sendCameraFocus("agent_detail", parcel.polygon);
  };

  /** Switch between paired variants (e.g. loading/unloading freight stations) in place. */
  const handleVariantSwitch = async (targetVariant: number) => {
    if (!agentData || variantSaving || !canEdit || targetVariant === agentData.variant) return;
    if (!scenarioMode && !SWITCHABLE_VARIANT_STATUSES.has(agentData.status)) return;
    setVariantSaving(true);
    const url = buildApiUrl(apiBaseUrl, pathTemplate, currentEntityId);
    try {
      const updated = await fetchApi<AgentResponse>(url, {
        method: "PATCH",
        headers: {
          "Content-Type": "application/json",
        },
        body: JSON.stringify({ variant: targetVariant }),
      });
      if (!mountedRef.current) return;
      playSound(okSound);
      setAgentData(updated.economic_agent);
      setRefreshKey((k) => k + 1);
      if (updated.economic_agent.is_bd) {
        void sendObjectsCommitted([], updated.economic_agent.agent_id).catch(console.error);
      }
    } catch (err) {
      console.error("Failed to switch agent variant:", err);
    } finally {
      if (mountedRef.current) setVariantSaving(false);
    }
  };

  /** Start (or resume) the work now, or hold it with an undetermined start date. */
  const handleStatusToggle = async (checked: boolean) => {
    if (!agentData || statusSaving || !canEdit) return;
    setStatusSaving(true);
    const url = buildApiUrl(apiBaseUrl, pathTemplate, currentEntityId);
    try {
      const updated = await fetchApi<AgentResponse>(url, {
        method: "PATCH",
        headers: {
          "Content-Type": "application/json",
        },
        body: JSON.stringify({
          construction_start_date: checked ? 0 : CONSTRUCTION_START_NEVER,
        }),
      });
      setAgentData(updated.economic_agent);
    } catch (err) {
      console.error("Failed to update agent status:", err);
    } finally {
      setStatusSaving(false);
    }
  };

  // Refetch data when the current agent ID changes.
  useEffect(() => {
    const controller = new AbortController();
    setLoading(true);
    setError(null);
    setSpatialWarnings([]);
    setHomeId(null);

    const url = buildApiUrl(apiBaseUrl, pathTemplate, currentEntityId);

    fetchApi<AgentResponse>(url, { signal: controller.signal })
      .then(async (response) => {
        const warnings = response.economic_agent.is_bd
          ? await fetchSpatialWarnings(apiBaseUrl, controller.signal)
          : [];
        if (!controller.signal.aborted) {
          setAgentData(response.economic_agent);
          setSpatialWarnings(warnings);
          setLoading(false);
          // 仮入居でも入居先IDは付く。実体のある住宅だけが /buildings に含まれる。
          const tenant = response.economic_agent;
          const id = tenant.building_agent_id;
          if (tenant.variant === VARIANT_HOUSEHOLD && id != null && id > 0) {
            const home = await fetchApi<{ bd_type?: number }>(
              buildApiUrl(apiBaseUrl, `/api/v1/buildings/${id}`),
              { signal: controller.signal },
            ).catch(() => null);
            if (!controller.signal.aborted && (home?.bd_type === BUILDING_HOUSE || home?.bd_type === BUILDING_APARTMENT)) {
              setHomeId(id);
            }
          }
        }
      })
      .catch((err: unknown) => {
        if (!controller.signal.aborted) {
          const message =
            describeError(err);
          setError(message);
          setLoading(false);
        }
      });

    return () => {
      controller.abort();
    };
  }, [apiBaseUrl, pathTemplate, currentEntityId, refreshKey]);

  // A household that is itself a building (humanoid factory) has no daily needs or family to describe.
  const isLivingHousehold = agentData?.type === TYPE_HOUSEHOLD && !agentData.is_bd;
  const hasDemandTab = isLivingHousehold && agentData.variant !== VARIANT_TOURIST;

  // Correct and initialize activeTab according to the current agent type.
  useEffect(() => {
    if (!agentData) return;

    const isImportOrExport = agentData.type === TYPE_TRADE;
    const showBasicInfo = !isImportOrExport;
    const hasBasicInfoTab = showBasicInfo;
    const hasEducationInfoTab = agentData.supply_product_id === PRODUCT_EDUCATION;
    const hasCargoInfoTab = isImportOrExport;

    const showBuildingPanel = agentData.is_bd;
    const showBuildingDetails = agentData.type === TYPE_BUILDING;
    const hasBuildingInfoTab = showBuildingPanel || showBuildingDetails;

    const demandAmount: Record<string, number> = agentData.demand_amount ?? {};
    const receivedAmount: Record<string, number> = agentData.received_amount ?? {};
    const acquiredAmount: Record<string, number> = agentData.remain_amount ?? {};
    const productIds = new Set([
      ...Object.keys(demandAmount),
      ...Object.keys(receivedAmount),
      ...Object.keys(acquiredAmount),
    ]);
    const hasDemand = Array.from(productIds).some(
      (id) =>
        (demandAmount[id] ?? 0) !== 0 ||
        (receivedAmount[id] ?? 0) !== 0 ||
        (acquiredAmount[id] ?? 0) !== 0
    );

    const showDemandInfo = !isImportOrExport && hasDemand;
    const showSupplyInfo = agentData.type === TYPE_STANDARD;
    const hasTradeInfoTab = (showDemandInfo || showSupplyInfo) && (!diorama || Boolean(agentData.public_facility));

    const showEmploymentInfo = agentData.type === TYPE_STANDARD && !diorama;
    const hasEmploymentInfoTab = showEmploymentInfo;

    const showConstructionTab = [
      STATUS_PENDING,
      STATUS_SCHEDULED_CONSTRUCTION,
      STATUS_CONSTRUCTING,
      STATUS_DEMOLISHING
    ].includes(agentData.status);

    const isPreConstruction =
      agentData.status === STATUS_SCHEDULED_CONSTRUCTION ||
      agentData.status === STATUS_PENDING;

    const availableIds: string[] = [];
    if (isPreConstruction) {
      if (showConstructionTab) availableIds.push("construction");
    } else {
      if (hasBasicInfoTab) availableIds.push("basic");
      if (hasDemandTab) availableIds.push("demand");
      if (hasEducationInfoTab) availableIds.push("education");
      if (hasCargoInfoTab) availableIds.push("cargo");
      if (hasBuildingInfoTab) availableIds.push("building");
      if (hasTradeInfoTab) availableIds.push("trade");
      if (hasEmploymentInfoTab) availableIds.push("employment");
      if (showConstructionTab) availableIds.push("construction");
    }

    if (availableIds.length > 0 && !availableIds.includes(activeTab)) {
      if (availableIds.includes("construction") && (agentData.status === STATUS_CONSTRUCTING || isPreConstruction)) {
        setActiveTab("construction");
      } else {
        setActiveTab(availableIds[0]);
      }
    }
  }, [agentData, activeTab, hasDemandTab, diorama]);

  /**
 * Navigate to another agent.
 * Push the new entity ID onto the history stack.
 */
  function navigateToAgent(entityId: string) {
    setEntityHistory((prev) => [...prev, entityId]);
  }

  /**
 * Return to the previous agent.
 */
  function navigateBack() {
    if (canGoBack) {
      setEntityHistory((prev) => prev.slice(0, -1));
    }
  }

  if (loading) {
    return <p className="agent-detail-muted">{t("common.loading")}</p>;
  }

  if (error || !agentData) {
    return (
      <div className="agent-detail-error">
        <strong>{t("common.fetchError")}</strong>
        <p>{error}</p>
      </div>
    );
  }

  const iconSrc = resolveAgentIcon(
    agentData.variant,
    agentData.type,
    agentData.is_bd,
    agentData.bd_type
  );

  const isImportOrExport = agentData.type === TYPE_TRADE;

  const isPreConstruction = agentData.status === STATUS_SCHEDULED_CONSTRUCTION || agentData.status === STATUS_PENDING;
  const constructionStopped = isConstructionStopped(agentData.status, agentData.construction_start_date);

  /**
   * Whether the city is negotiating to acquire the agent (a player purchase) or its parcel (land acquisition).
   * Either way the agent becomes a public facility once agreed, so the icon gets the public facility frame, dotted.
   */
  const underAcquisition = agentData.under_acquisition === true;

  const parcelId = agentData.parcel_id ?? 0; // Values of 0 or less have no parcel.

  /**
 * Get the variant display name from master data.
 * Landmarks (landmark>0) share the generic variant name "Landmark", so display the landmark's
 * own name (such as the Grand Observation Tower).
 */
  const variantName =
    (agentData.landmark != null && agentData.landmark > 0
      ? masterData?.landmarks?.[agentData.landmark]?.display_name
      : undefined) ?? masterData?.agents[agentData.variant]?.display_name;

  /**
 * Whether the agent has building geometry (a site). The city government has none until City Hall
 * is placed when founding the city. Any building with geometry gets a button opening the appearance
 * window (building_appearance), regardless of status.
 */
  const hasBuildingBody = agentData.is_bd && (agentData.parcel_id ?? 0) > 0;

  // Variants belonging to the same switchable_variants group as this building.
  const switchableVariants = agentData.is_bd
    ? (Object.values(masterData?.switchable_variants ?? {}).find(
        (group) => group.variants.includes(agentData.variant),
      )?.variants ?? [])
    : [];
  const canSwitchVariant =
    canEdit &&
    !variantSaving &&
    (scenarioMode || SWITCHABLE_VARIANT_STATUSES.has(agentData.status));

  /** Whether City Hall can be relocated. Show the relocation button only when it has a site. */
  const isRelocatableCityHall = agentData.type === TYPE_CITY && hasBuildingBody;

  // Display conditions for each detail section.
  const showBasicInfo = !isImportOrExport;
  const showHouseholdInfo = isLivingHousehold;
  const canVisitHome = showHouseholdInfo && homeId != null && homeId === agentData.building_agent_id;
  const enterRoomTitle = canVisitHome ? t("agent.visitHome") : t("agent.enterMayorOffice");
  const hasBasicInfoTab = showBasicInfo;
  const hasEducationInfoTab = agentData.supply_product_id === PRODUCT_EDUCATION;

  const hasCargoInfoTab = isImportOrExport;

  const showBuildingPanel = agentData.is_bd;
  const showBuildingDetails = agentData.type === TYPE_BUILDING;
  const hasBuildingInfoTab = showBuildingPanel || showBuildingDetails;

  const demandAmount: Record<string, number> = agentData.demand_amount ?? {};
  const receivedAmount: Record<string, number> = agentData.received_amount ?? {};
  const acquiredAmount: Record<string, number> = agentData.remain_amount ?? {};
  const productIds = new Set([
    ...Object.keys(demandAmount),
    ...Object.keys(receivedAmount),
    ...Object.keys(acquiredAmount),
  ]);
  const hasDemand = Array.from(productIds).some(
    (id) =>
      (demandAmount[id] ?? 0) !== 0 ||
      (receivedAmount[id] ?? 0) !== 0 ||
      (acquiredAmount[id] ?? 0) !== 0
  );

  const showDemandInfo = !isImportOrExport && hasDemand;
  const showSupplyInfo = agentData.type === TYPE_STANDARD;
  const hasTradeInfoTab = (showDemandInfo || showSupplyInfo) && (!diorama || Boolean(agentData.public_facility));

  const showEmploymentInfo = agentData.type === TYPE_STANDARD && !diorama;
  const hasEmploymentInfoTab = showEmploymentInfo;

  const showConstructionTab = [
    STATUS_PENDING,
    STATUS_SCHEDULED_CONSTRUCTION,
    STATUS_CONSTRUCTING,
    STATUS_DEMOLISHING
  ].includes(agentData.status);

  const showConstructionSign =
    agentData.is_bd &&
    (isPreConstruction || agentData.status === STATUS_CONSTRUCTING) &&
    !isGradingVariant(agentData.variant);

  const tabs: { id: string; label: string }[] = [];
  if (showConstructionSign) {
    // The construction sign replaces the tabs.
  } else if (isPreConstruction) {
    if (showConstructionTab) {
      tabs.push({ id: "construction", label: t("agent.tabConstructionInfo", "建設工事") });
    }
  } else {
    if (hasBasicInfoTab) {
      tabs.push({ id: "basic", label: t("agent.tabBasicInfo", "基本情報") });
    }
    if (hasDemandTab) {
      tabs.push({ id: "demand", label: t("householdDemand.tab") });
    }
    if (hasEducationInfoTab) {
      tabs.push({ id: "education", label: t("agent.tabEducationInfo", "教育") });
    }
    if (hasCargoInfoTab) {
      tabs.push({ id: "cargo", label: t("agent.tabCargoInfo", "荷役情報") });
    }
    if (hasBuildingInfoTab) {
      tabs.push({ id: "building", label: t("agent.tabBuildingInfo", "建物情報") });
    }
    if (hasTradeInfoTab) {
      // 観光客の受け入れとして見せる施設(SupplyInfoPanel)はタブ名も揃える。
      tabs.push({
        id: "trade",
        label: agentData.tourist_capacity != null
          ? t("agent.tabTourismInfo")
          : t("agent.tabTradeInfo", "需給・取引"),
      });
    }
    if (hasEmploymentInfoTab) {
      tabs.push({ id: "employment", label: t("agent.tabEmploymentInfo", "雇用情報") });
    }
    if (showConstructionTab) {
      tabs.push({ id: "construction", label: t("agent.tabConstructionInfo", "建設工事") });
    }
  }

  async function handleEnterRoom() {
    if (enteringRoom || epochExecuting) return;
    const householdId = canVisitHome ? agentData?.agent_id : null;
    setEnteringRoom(true);
    try {
      const confirmed = await requestConfirm({
        titleKey: householdId ? "agent.visitHome" : "agent.enterMayorOffice",
        message: householdId ? t("agent.visitHomeConfirm") : t("agent.enterMayorOfficeConfirm"),
        confirmLabel: t("common.yes"),
        cancelLabel: t("common.no"),
      });
      if (!confirmed || !mountedRef.current) return;
      if (householdId && homeId) {
        // 部屋の小物のツールチップ。どの小物がどの商品を表すかは Unity が決めるので、注文か購入のある商品をすべて送る。
        const locale = resolveIntlLocale(i18n.language);
        const amount = (value: number | undefined) => (value ?? 0).toLocaleString(locale, { maximumFractionDigits: 2 });
        const goodsLabels = Object.fromEntries(
          [...new Set([...Object.keys(demandAmount), ...Object.keys(receivedAmount)])]
            .filter((id) => (demandAmount[id] ?? 0) !== 0 || (receivedAmount[id] ?? 0) !== 0)
            .map((id) => {
              const product = masterData?.products[Number(id)];
              return [`product_${id}`, t("agent.homeGoodsTooltip", {
                product: product?.display_name ?? id,
                unit: product?.unit ?? "",
                received: amount(receivedAmount[id]),
                demand: amount(demandAmount[id]),
              })];
            })
        );
        await sendInteriorEnter({
          windowType: "agent_detail",
          kind: "household",
          buildingId: homeId,
          labels: { household_door: t("mayorOffice.leaveChairTooltip"), ...goodsLabels },
          payload: { household_id: householdId, use_loading_overlay: true, allow_gameplay_ui: true },
        });
        return;
      }
      if (!isRelocatableCityHall) return;
      await invoke("open_registered_window", {
        windowType: "mayor_office_letter",
        params: {
          extra: {
            mode: "visit",
            openedAt: Date.now(),
          },
        },
      });
    } catch (err) {
      console.error("Failed to enter room:", err);
    } finally {
      if (mountedRef.current) setEnteringRoom(false);
    }
  }

  function handleOperationClick(event: MouseEvent<HTMLDivElement>) {
    const button = (event.target as HTMLElement).closest<HTMLButtonElement>(".operation-panel .operation-btn");
    if (button && !button.disabled) {
      playSound(okSound);
    }
  }

  function handleAlertAction(action: AlertAction) {
    playSound(okSound);
    if (action.kind === "tab") {
      setActiveTab(action.tab);
      return;
    }
    void invoke("open_registered_window", {
      windowType: action.windowType,
      ...(action.entityId != null ? { entityId: action.entityId } : {}),
      ...(action.params != null ? { params: action.params } : {}),
    }).catch(console.error);
  }

  return (
    <div className="agent-detail" onClick={handleOperationClick}>
      {canGoBack && (
        <button
          className="agent-detail-back"
          onClick={navigateBack}
          type="button"
        >
          {readingArrow(i18n.language, true)} {t("agent.back")}
        </button>
      )}

      <InfoHeader
        iconSrc={iconSrc}
        status={agentData.status}
        statusReason={agentData.status_reason}
        variantName={variantName}
        name={agentData.name}
        constructionProgress={agentData.construction_progress}
        iconLabel={
          underAcquisition
            ? t("agent.underAcquisition")
            : agentData.public_facility
              ? t("agent.publicFacility")
              : undefined
        }
        iconFrameDotted={underAcquisition}
        onNameSave={agentData.public_facility && canEdit ? handleNameSave : undefined}
        onFocusCamera={parcelId > 0 ? () => void focusCamera(parcelId).catch(console.error) : undefined}
        guideUrl={buildingGuideUrl(agentData.variant, masterData?.agents[agentData.variant], i18n.language)}
      />

      <AgentAlertsPanel
        alert={agentData.alert}
        warning={buildingWarningMask(agentData, spatialWarnings)}
        roadAccessWarning={evaluateRoadAccessWarning(agentData, masterData)}
        agent={agentData}
        masterData={masterData}
        canEdit={canEdit}
        scenarioMode={scenarioMode}
        availableTabs={tabs.map((tab) => tab.id)}
        onAction={handleAlertAction}
      />

      {/*
 * Construction project tags and a toggle to hide only this building in the 3D view.
 * Tags can be changed only for public facilities awaiting or undergoing construction, so show this
 * row only then. (Tags persist after completion and count as completed in the construction projects window.)
 */}
      {agentData.is_bd && isTaggable("agent", agentData.status, agentData.public_facility) && (
        <TagRow apiBaseUrl={apiBaseUrl} kind="agent" entityId={agentData.agent_id} disabled={!canEdit} />
      )}

      {/* Banner for a waiting work: on hold before construction, or stopped during it. */}
      {agentData.is_bd && (agentData.status === STATUS_PENDING || constructionStopped) && (
        <div className="pending-banner pending-banner--active">
          <span className="pending-banner__text">
            {constructionWaitText(
              t, agentData.status, agentData.construction_start_date ?? 0,
              t("agent.pendingWarning", "この建物は計画中です。着工を指示してください。"),
              resolveIntlLocale(i18n.language),
            )}
          </span>
          <button
            className="pending-banner__btn"
            type="button"
            disabled={statusSaving || !canEdit}
            onClick={() => void handleStatusToggle(true)}
          >
            <img src={rocketIcon} alt="rocket" />
            {constructionStopped ? t("construction.resume") : t("agent.action.startConstruction", "着工")}
          </button>
        </div>
      )}

      {/*
 * Public facilities show a control panel card combining operation buttons, target utilization
 * / construction speed, and abandonment. Private agents only show the operation button row.
 */}
      {agentData.public_facility ? (
        <PublicFacilityPanel
          agent={agentData}
          apiBaseUrl={apiBaseUrl}
          onActionPerformed={() => setRefreshKey((k) => k + 1)}
          utilizationTarget={utilizationTarget}
          setUtilizationTarget={setUtilizationTarget}
          onUtilizationCommit={handleUtilizationTargetChange}
          constructionCostPerEpoch={constructionCostPerEpoch}
          remainingEpochs={remainingEpochs}
          disabled={!canEdit}
        />
      ) : (
        <AgentOperationPanel
          agent={agentData}
          apiBaseUrl={apiBaseUrl}
          onActionPerformed={() => setRefreshKey((k) => k + 1)}
          disabled={!canEdit}
          purchasable={!diorama}
        />
      )}

      {/* Large direction toggle for switchable variant pairs (e.g. loading/unloading stations). */}
      {switchableVariants.length >= 2 && (
        <div
          className="agent-detail-variant-switch"
          role="group"
          aria-label={t("agentList.colVariant")}
        >
          {switchableVariants.map((vid) => {
            const isCurrent = vid === agentData.variant;
            const label = masterData?.agents[vid]?.display_name ?? String(vid);
            return (
              <button
                key={vid}
                type="button"
                className={[
                  "agent-detail-variant-switch__btn",
                  isCurrent && "agent-detail-variant-switch__btn--active",
                ]
                  .filter(Boolean)
                  .join(" ")}
                aria-pressed={isCurrent}
                disabled={!canSwitchVariant}
                onClick={() => void handleVariantSwitch(vid)}
              >
                {label}
              </button>
            );
          })}
        </div>
      )}

      {(isRelocatableCityHall || canVisitHome) && (
        <div className="operation-panel">
          {isRelocatableCityHall && (
            <button
              className="operation-btn"
              type="button"
              title={t("agent.relocateCityHall")}
              disabled={!canEdit}
              onClick={() => {
                void invoke("open_registered_window", {
                  windowType: "building_construction",
                  params: {
                    extra: {
                      relocateCityHall: true,
                      titleKey: "building_construction.relocateTitle",
                    },
                  },
                });
              }}
            >
              <RelocateIcon />
            </button>
          )}
          <button
            className="operation-btn"
            type="button"
            data-guide={canVisitHome ? "visit-home" : undefined}
            title={enterRoomTitle}
            aria-label={enterRoomTitle}
            disabled={enteringRoom || epochExecuting}
            onClick={() => void handleEnterRoom()}
          >
            <EnterRoomIcon />
          </button>
        </div>
      )}

      {showConstructionSign && (
        <ConstructionSign agent={agentData} apiBaseUrl={apiBaseUrl} refreshKey={refreshKey} />
      )}

      {/*
 * Agents in planning have no meaningful existing data to display, so show only delete/edit buttons
 * and omit detail sections (except when there is a construction work tab).
 */}
      {tabs.length > 0 && (
        <div className="agent-detail-tabs">
          {tabs.map((tab) => (
            <button
              key={tab.id}
              className={[
                "agent-detail-tab",
                tab.id === activeTab && "agent-detail-tab--active",
              ]
                .filter(Boolean)
                .join(" ")}
              type="button"
              onClick={() => setActiveTab(tab.id)}
            >
              {tab.label}
            </button>
          ))}
        </div>
      )}

      {tabs.length > 0 && (
        <div className="agent-detail-tab-content">
          {activeTab === "basic" && hasBasicInfoTab && !isPreConstruction && (
            <>
              <AgentBasicInfoPanel
                agent={agentData}
                showAccounts={!diorama}
                onNavigate={navigateToAgent}
              />
              {showHouseholdInfo && <HouseholdInfoPanel agent={agentData} />}
            </>
          )}

          {activeTab === "demand" && hasDemandTab && !isPreConstruction && (
            <HouseholdDemandPanel
              key={agentData.agent_id}
              apiBaseUrl={apiBaseUrl}
              agentId={String(agentData.agent_id)}
              refreshKey={refreshKey}
              executing={epochExecuting}
            />
          )}

          {activeTab === "education" && hasEducationInfoTab && !isPreConstruction && (
            <EducationTabPanel
              agent={agentData}
              apiBaseUrl={apiBaseUrl}
              pathTemplate={pathTemplate}
              onSaved={() => setRefreshKey((k) => k + 1)}
              disabled={!canEdit}
            />
          )}

          {activeTab === "cargo" && hasCargoInfoTab && !isPreConstruction && (
            <CargoInfoPanel agent={agentData} apiBaseUrl={apiBaseUrl} />
          )}

          {activeTab === "building" && hasBuildingInfoTab && !isPreConstruction && (
            <>
              {showBuildingPanel && <BuildingInfoPanel agent={agentData} />}
              {showBuildingPanel && <ParkingInfoPanel agent={agentData} />}
              <BuildingInfo agent={agentData} onNavigate={navigateToAgent} />
            </>
          )}

          {activeTab === "trade" && hasTradeInfoTab && !isPreConstruction && (
            <>
              {/* Shown only for facilities that send or receive infrastructure goods (checked inside the component). */}
              <InfraConnectionPanel agent={agentData}>
                {hasSupplyGraph && <SupplyChainSection {...supplyGraph} />}
              </InfraConnectionPanel>
              {showDemandInfo && <DemandInfoPanel agent={agentData} />}
              {showSupplyInfo && <SupplyInfoPanel agent={agentData} />}
            </>
          )}

          {activeTab === "employment" && hasEmploymentInfoTab && !isPreConstruction && (
            <>
              {showEmploymentInfo && <EmploymentInfoPanel agent={agentData} />}
            </>
          )}

          {activeTab === "construction" && showConstructionTab && (
            isGradingVariant(agentData.variant) ? (
              <GradingConstructionInfoPanel
                agent={agentData}
                apiBaseUrl={apiBaseUrl}
                refreshKey={refreshKey}
              />
            ) : (
              <BuildingConstructionInfoPanel
                agent={agentData}
                apiBaseUrl={apiBaseUrl}
                refreshKey={refreshKey}
              />
            )
          )}
        </div>
      )}

      {hasBuildingBody && (
        <button
          className="property-edit-open-btn"
          type="button"
          disabled={!canEdit}
          onClick={() => {
            void invoke("open_registered_window", {
              windowType: "building_appearance",
              entityId: currentEntityId,
            });
          }}
        >
          {t("agent.editAppearance")}
        </button>
      )}

      {scenarioMode && (
        <button
          className="property-edit-open-btn"
          type="button"
          disabled={!canEdit}
          onClick={() => {
            void invoke("open_registered_window", {
              windowType: "property_edit",
              params: { extra: { entityType: "agent", entityId: currentEntityId } },
            });
          }}
        >
          {t("property_edit.openEditor", "Edit properties")}
        </button>
      )}
    </div>
  );
}
