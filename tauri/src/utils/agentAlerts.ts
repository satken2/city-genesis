import {
  ALERT_ROAD_ACCESS_WARNING_DISTANCE_M,
  BD_CATEGORY_EDUCATION,
  BD_CATEGORY_OTHER,
  BD_CATEGORY_STATION,
  GOODS_INFRASTRUCTURE,
  GOODS_TRANSIT,
  GRADING_VARIANTS,
  PARCEL_WATER,
  PATH_ELECTRICITY,
  PATH_MONORAIL,
  PATH_PIPELINE,
  PATH_STATION_HOUSE,
  PATH_STREET,
  PATH_TRACK,
  PATH_WATER,
  PRODUCT_HIGH_ELECTRICITY,
  PRODUCT_HIGH_WATER,
  PRODUCT_MONORAIL_VEHICLE,
  VARIANT_CITY,
  VARIANT_FIRE_STATION,
  VARIANT_POLICE_STATION,
} from "../constants";
import { isInfraPathType, PATH_TYPES_HIDDEN_IN_BUILD_PANEL } from "../local-constants";
import type { AgentData, AgentMasterEntry, MasterData } from "../types";
import { buildApiUrl, fetchApi } from "./api";

/**
 * 道路からの離れすぎ警告を出す接道距離(m)のしきい値。
 * コアの共有定数 ALERT_ROAD_ACCESS_WARNING_DISTANCE_M(3Dアラート ALERT_AGENT_ROAD_FAR と同一基準)をそのまま使う。
 */
export const ROAD_ACCESS_WARNING_DISTANCE_M = ALERT_ROAD_ACCESS_WARNING_DISTANCE_M;

export type RoadAccessWarning =
  | { kind: "noRoad" }
  | { kind: "farFromRoad"; distanceM: number };

/** Spatial warning returned by Unity's alert API. warning uses a separate bit field from agent alert. */
export type SpatialWarning = {
  entity_type: string;
  id: number;
  warning: number;
};

type AlertsResponse = {
  warnings?: SpatialWarning[];
};

export async function fetchSpatialWarnings(
  apiBaseUrl: string,
  signal?: AbortSignal,
): Promise<SpatialWarning[]> {
  const response = await fetchApi<AlertsResponse>(
    buildApiUrl(apiBaseUrl, "/api/v1/alerts/"),
    { signal },
  );
  return response.warnings ?? [];
}

/** Select the same warnings as Unity by building/containing parcel ID, without reevaluating thresholds such as sanitation. */
export function buildingWarningMask(
  agent: Pick<AgentData, "agent_id" | "is_bd" | "parcel_id">,
  warnings: SpatialWarning[],
): number {
  if (!agent.is_bd) return 0;
  const targets: Partial<Record<string, number>> = {
    agent: agent.agent_id,
    parcel: agent.parcel_id ?? 0,
  };
  return warnings.reduce((mask, item) => {
    const targetId = targets[item.entity_type];
    return targetId != null && targetId > 0 && targetId === item.id
      ? mask | item.warning
      : mask;
  }, 0);
}

/**
 * 建物の立地区画が道路から離れすぎているか(または接道道路がないか)を判定する。
 * コアが計算済みの接道距離(front_path_distance)と接道ID(front_path_id)のみを使い、
 * 接道を持たない海上区画(PARCEL_WATER)と造成工事は対象外とする。
 */
export function evaluateRoadAccessWarning(
  agent: Pick<
    AgentData,
    "is_bd" | "variant" | "parcel_id" | "parcel_type" | "front_path_id" | "front_path_distance"
  >,
): RoadAccessWarning | null {
  if (!agent.is_bd || (agent.parcel_id ?? 0) <= 0) return null;
  if (GRADING_VARIANTS.includes(agent.variant)) return null;
  if (agent.parcel_type === PARCEL_WATER) return null;
  if (agent.front_path_id == null && agent.front_path_distance == null) return null;
  if (agent.front_path_id != null && agent.front_path_id <= 0) {
    return { kind: "noRoad" };
  }
  const dist = agent.front_path_distance;
  if (dist != null && Number.isFinite(dist) && dist >= ROAD_ACCESS_WARNING_DISTANCE_M) {
    return { kind: "farFromRoad", distanceM: Math.round(dist) };
  }
  return null;
}

/**
 * 施設マスター定義から授受するインフラ財(GOODS_INFRASTRUCTURE)を抽出する。
 * 実行時の demand_amount / received_amount は通常施設にも値が入り得るため参照しない。
 */
export function getAgentInfraProducts(
  agentMaster: AgentMasterEntry | undefined,
  masterData: Pick<MasterData, "products"> | null,
): { consumed: number[]; supplied: number | null; all: number[] } {
  if (!agentMaster || !masterData) {
    return { consumed: [], supplied: null, all: [] };
  }
  const isInfraProduct = (pid: number) =>
    masterData.products[pid]?.type === GOODS_INFRASTRUCTURE;
  const consumed = Object.keys(agentMaster.materials ?? {})
    .map(Number)
    .filter(isInfraProduct);
  const supplied =
    agentMaster.supply != null && isInfraProduct(agentMaster.supply)
      ? agentMaster.supply
      : null;
  const all = supplied != null && !consumed.includes(supplied)
    ? [...consumed, supplied]
    : consumed;
  return { consumed, supplied, all };
}

/** インフラ未接続警告の文言キーと、接続に使う建設メニューの解決結果。 */
export type InfraConnectionTarget =
  | {
      /** agent.alerts.<textKey>.title / .description を参照する。 */
      textKey:
        | "infraDisconnectedElectricity"
        | "infraDisconnectedWater"
        | "infraDisconnectedPipeline"
        | "infraDisconnectedDepotTrack"
        | "infraDisconnected";
      /** agent.alerts.actions.<actionLabelKey> を参照する。 */
      actionLabelKey:
        | "buildPowerLine"
        | "buildWaterPipe"
        | "buildPipeline"
        | "buildTrack"
        | "buildInfraPath";
      pathCategory: number | null;
    }
  | {
      textKey: "infraDisconnectedFreightLine";
      actionLabelKey: "createFreightLine";
      transitPathId: number;
    };

/**
 * 施設のインフラ財と接続形態から、プレイヤーに分かりやすい未接続文言と開く建設画面を決める。
 * バリアント番号を直書きせず、マスター属性(supply/materials/bd_category/paths.infra_products/transit)だけで導出する。
 */
export function resolveInfraConnectionTarget(
  agent: Pick<AgentData, "variant" | "depot_node_id"> | undefined,
  masterData: Pick<MasterData, "agents" | "products" | "paths" | "transit"> | null | undefined,
): InfraConnectionTarget {
  const fallback: InfraConnectionTarget = {
    textKey: "infraDisconnected",
    actionLabelKey: "buildInfraPath",
    pathCategory: null,
  };
  if (!agent || !masterData) return fallback;
  const agentMaster = masterData.agents[agent.variant];
  const { all: infraPids } = getAgentInfraProducts(agentMaster, masterData);
  if (!agentMaster || infraPids.length === 0) return fallback;

  // 車両基地は走行網とインフラ端子を共用するため、電化軌道の建設メニューへ案内する。
  const isDepot =
    (agent.depot_node_id ?? 0) > 0 ||
    (agentMaster.supply != null && masterData.products[agentMaster.supply]?.type === GOODS_TRANSIT);
  if (isDepot) {
    const pathCategory =
      agentMaster.supply === PRODUCT_MONORAIL_VEHICLE ? PATH_MONORAIL : PATH_TRACK;
    return {
      textKey: "infraDisconnectedDepotTrack",
      actionLabelKey: "buildTrack",
      pathCategory,
    };
  }

  const paths = Object.values(masterData.paths ?? {});
  const dedicatedInfraPath = paths.find(
    (entry) => isInfraPathType(entry.type) && entry.infra_products?.some((pid) => infraPids.includes(pid)),
  );
  const freightTransit = Object.values(masterData.transit ?? {}).find((entry) =>
    masterData.paths?.[entry.transit_path_id]?.infra_products?.some((pid) => infraPids.includes(pid)),
  );
  // 貨物駅(駅カテゴリ)や貨物路線専用の財は、インフラパスではなく貨物路線の作成へ案内する。
  if (freightTransit && (agentMaster.bd_category === BD_CATEGORY_STATION || !dedicatedInfraPath)) {
    return {
      textKey: "infraDisconnectedFreightLine",
      actionLabelKey: "createFreightLine",
      transitPathId: freightTransit.transit_path_id,
    };
  }

  if (infraPids.includes(PRODUCT_HIGH_ELECTRICITY)) {
    return {
      textKey: "infraDisconnectedElectricity",
      actionLabelKey: "buildPowerLine",
      pathCategory: PATH_ELECTRICITY,
    };
  }
  if (infraPids.includes(PRODUCT_HIGH_WATER)) {
    return {
      textKey: "infraDisconnectedWater",
      actionLabelKey: "buildWaterPipe",
      pathCategory: PATH_WATER,
    };
  }
  if (dedicatedInfraPath?.type === PATH_PIPELINE) {
    return {
      textKey: "infraDisconnectedPipeline",
      actionLabelKey: "buildPipeline",
      pathCategory: PATH_PIPELINE,
    };
  }

  const fallbackPath =
    dedicatedInfraPath ??
    paths.find(
      (entry) =>
        !PATH_TYPES_HIDDEN_IN_BUILD_PANEL.includes(entry.type) &&
        entry.infra_products?.some((pid) => infraPids.includes(pid)),
    );
  return {
    textKey: "infraDisconnected",
    actionLabelKey: "buildInfraPath",
    pathCategory: fallbackPath?.type ?? null,
  };
}

/** 警告カードをクリックしたときの遷移先。 */
export type AlertAction =
  | {
      kind: "window";
      windowType: string;
      entityId?: string;
      params?: { extra: Record<string, unknown> };
      /** true の場合、読み取り専用プレイモードではクリック不可にする。 */
      edits?: boolean;
      labelKey: string;
    }
  | {
      kind: "tab";
      tab: string;
      labelKey: string;
    };

export type AlertActionOptions = {
  canEdit: boolean;
  scenarioMode: boolean;
  availableTabs: readonly string[];
};

function filterByPlayMode(action: AlertAction | null, canEdit: boolean): AlertAction | null {
  if (!action) return null;
  if (action.kind === "window" && action.edits && !canEdit) return null;
  return action;
}

/**
 * 経済主体の警告カード1件に対応するクリックアクションを返す。
 * accidentalFire / crimeSign は消防・警察が機能して被害を抑止できた記録のため、建設案内を出さず null を返す。
 */
export function resolveAgentAlertAction(
  cardKey: string,
  agent: Pick<AgentData, "agent_id" | "variant" | "parcel_id" | "public_facility" | "depot_node_id"> | undefined,
  masterData: Pick<MasterData, "agents" | "products" | "paths" | "transit"> | null | undefined,
  options: AlertActionOptions,
): AlertAction | null {
  if (!agent) return null;
  const { canEdit, scenarioMode, availableTabs } = options;

  let action: AlertAction | null = null;
  switch (cardKey) {
    case "accidentalFire":
    case "crimeSign":
      return null;
    case "constructionShortage":
    case "budgetCapped":
      action = {
        kind: "window",
        windowType: "city_budget",
        params: { extra: { initialEditing: true } },
        edits: true,
        labelKey: "agent.alerts.actions.openBudget",
      };
      break;
    case "onFire":
      action = {
        kind: "window",
        windowType: "building_construction",
        params: { extra: { initialVariant: VARIANT_FIRE_STATION } },
        edits: true,
        labelKey: "agent.alerts.actions.buildFireStation",
      };
      break;
    case "crime":
      action = {
        kind: "window",
        windowType: "building_construction",
        params: { extra: { initialVariant: VARIANT_POLICE_STATION } },
        edits: true,
        labelKey: "agent.alerts.actions.buildPoliceStation",
      };
      break;
    case "infraDisconnected": {
      const target = resolveInfraConnectionTarget(agent, masterData);
      if ("transitPathId" in target) {
        action = {
          kind: "window",
          windowType: "transit_creation",
          params: { extra: { initialTransitPathId: target.transitPathId } },
          edits: true,
          labelKey: `agent.alerts.actions.${target.actionLabelKey}`,
        };
      } else {
        action = {
          kind: "window",
          windowType: "path_build",
          ...(target.pathCategory != null ? { params: { extra: { initialCategory: target.pathCategory } } } : {}),
          edits: true,
          labelKey: `agent.alerts.actions.${target.actionLabelKey}`,
        };
      }
      break;
    }
    case "noRoadAccess":
    case "farFromRoad":
      action = {
        kind: "window",
        windowType: "path_build",
        params: { extra: { initialCategory: PATH_STREET } },
        edits: true,
        labelKey: "agent.alerts.actions.buildRoad",
      };
      break;
    case "nonconforming":
      if ((agent.parcel_id ?? 0) > 0) {
        action = {
          kind: "window",
          windowType: "parcel_detail",
          entityId: String(agent.parcel_id),
          labelKey: "agent.alerts.actions.openParcel",
        };
      }
      break;
    case "sanitationWarning":
      action = {
        kind: "window",
        windowType: "city_notifications",
        params: { extra: { initialSelection: { kind: "indicator", id: "sanitation" } } },
        labelKey: "agent.alerts.actions.openSanitationDiagnosis",
      };
      break;
    case "highSkillShortage":
      action = {
        kind: "window",
        windowType: "building_construction",
        params: { extra: { initialCategory: BD_CATEGORY_EDUCATION } },
        edits: true,
        labelKey: "agent.alerts.actions.buildEducation",
      };
      break;
    case "capacityTight": {
      const agentMaster = masterData?.agents[agent.variant];
      const buildable =
        agentMaster?.building === true &&
        !agentMaster.slum &&
        !GRADING_VARIANTS.includes(agent.variant) &&
        agent.variant !== VARIANT_CITY &&
        (scenarioMode || !agentMaster.template_only);
      if (buildable) {
        action = {
          kind: "window",
          windowType: "building_construction",
          params: { extra: { initialCategory: agentMaster.bd_category ?? BD_CATEGORY_OTHER } },
          edits: true,
          labelKey: "agent.alerts.actions.buildFacility",
        };
      } else if (availableTabs.includes("trade")) {
        action = {
          kind: "tab",
          tab: "trade",
          labelKey: "agent.alerts.actions.openTradeTab",
        };
      }
      break;
    }
    case "facilityWarning":
    case "infraWarning":
      action = {
        kind: "window",
        windowType: "city_notifications",
        params: { extra: { initialSelection: { kind: "facility", id: agent.agent_id } } },
        labelKey: "agent.alerts.actions.openDiagnosis",
      };
      break;
    case "materialShortage":
      if (agent.public_facility) {
        action = {
          kind: "window",
          windowType: "city_notifications",
          params: { extra: { initialSelection: { kind: "facility", id: agent.agent_id } } },
          labelKey: "agent.alerts.actions.openDiagnosis",
        };
      } else if (availableTabs.includes("trade")) {
        action = {
          kind: "tab",
          tab: "trade",
          labelKey: "agent.alerts.actions.openTradeTab",
        };
      }
      break;
    case "laborShortage":
      if (agent.public_facility) {
        action = {
          kind: "window",
          windowType: "city_notifications",
          params: { extra: { initialSelection: { kind: "facility", id: agent.agent_id } } },
          labelKey: "agent.alerts.actions.openDiagnosis",
        };
      } else if (availableTabs.includes("employment")) {
        action = {
          kind: "tab",
          tab: "employment",
          labelKey: "agent.alerts.actions.openEmploymentTab",
        };
      }
      break;
  }

  return filterByPlayMode(action, canEdit);
}

/** パス詳細パネルの警告カードに対応するクリックアクションを返す。 */
export function resolvePathAlertAction(
  cardKey: "constructionShortage" | "accident" | "noStationHouse",
  canEdit: boolean,
): AlertAction | null {
  let action: AlertAction;
  switch (cardKey) {
    case "constructionShortage":
      action = {
        kind: "window",
        windowType: "city_budget",
        params: { extra: { initialEditing: true } },
        edits: true,
        labelKey: "agent.alerts.actions.openBudget",
      };
      break;
    case "accident":
      action = {
        kind: "window",
        windowType: "city_regulation",
        params: { extra: { initialTab: "traffic" } },
        edits: true,
        labelKey: "path.alerts.actions.openTrafficRegulation",
      };
      break;
    case "noStationHouse":
      action = {
        kind: "window",
        windowType: "path_build",
        params: { extra: { initialCategory: PATH_STATION_HOUSE } },
        edits: true,
        labelKey: "path.alerts.actions.buildStationHouse",
      };
      break;
  }
  return filterByPlayMode(action, canEdit);
}
