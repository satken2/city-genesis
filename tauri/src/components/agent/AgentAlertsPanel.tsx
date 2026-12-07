/**
 * Agent alert card list
 *
 * A shared component that reads agent alerts and spatial warnings on the building and its parcel,
 * and vertically lists an icon, title, and description card for each set bit.
 * Placed at the top of the agent detail panel (AgentDetailPanel).
 *
 * - Agent cards are defined in ALERT_CARDS, and spatial warnings in WARNING_CARDS.
 *   Text uses the i18n keys agent.alerts.<key>.
 * - インフラ網未接続は施設のマスター定義に応じて「送電線」「導水管」など具体的な文言へ出し分ける。
 * - 次の対処画面があるカードはボタンとして描画し、クリックで該当画面またはパネル内タブへ案内する。
 * - Unity のビルボード表示とは独立し、詳細画面専用の生産制約も表示する。
 *   運営不能の原因を表示できる場合は、重複する公共施設の総括警告を省く。
 * - Spatial warnings use the same API evaluation results as Unity, in a separate bit field from alerts.
 * - Renders nothing when no bits are set.
 */

import { useTranslation } from "react-i18next";
import { readingArrow } from "../../utils/locale";
import {
  ALERT_AGENT_CONSTRUCTION_SHORTAGE,
  ALERT_AGENT_ON_FIRE,
  ALERT_AGENT_ACCIDENTAL_FIRE,
  ALERT_AGENT_CRIME,
  ALERT_AGENT_CRIME_SIGN,
  ALERT_AGENT_INFRA_DISCONNECTED,
  ALERT_AGENT_LABOR_SHORTAGE,
  ALERT_AGENT_MATERIAL_SHORTAGE,
  ALERT_AGENT_HIGH_SKILL_SHORTAGE,
  ALERT_AGENT_BUDGET_CAPPED,
  ALERT_AGENT_CAPACITY_TIGHT,
  ALERT_AGENT_NONCONFORMING,
  ALERT_DISPLAY_FACILITY_WARNING,
  ALERT_DISPLAY_SANITATION_WARNING,
  ALERT_DISPLAY_INFRA_WARNING,
} from "../../constants";
import type { AgentData, MasterData } from "../../types";
import shortageIcon from "../../assets/images/ui/agent_panel/bribery.png";
import fireIcon from "../../assets/images/ui/agent_panel/fire.png";
import materialShortageIcon from "../../assets/images/alerts/material-shortage.svg";
import facilityWarningIcon from "../../assets/images/alerts/facility-inoperative.svg";
import sanitationWarningIcon from "../../assets/images/alerts/sanitation.png";
import infraWarningIcon from "../../assets/images/alerts/electricity.png";
import capacityTightIcon from "../../assets/images/alerts/capacity-tight.svg";
import infraDisconnectedIcon from "../../assets/images/alerts/infra-disconnected.svg";
import nonconformingIcon from "../../assets/images/alerts/nonconforming.svg";
import roadFarIcon from "../../assets/images/alerts/road-far.svg";
import {
  resolveAgentAlertAction,
  resolveInfraConnectionTarget,
  type AlertAction,
  type RoadAccessWarning,
} from "../../utils/agentAlerts";
import "./AgentDetailPanel.css";

type AlertCardDef = {
  bit: number;
  icon: string;
  /** Suffix of the i18n key. References agent.alerts.<key>.title / .description. */
  key: string;
};

// Mapping from bits to card definitions. Display order follows this array.
// Bits without dedicated icons temporarily reuse the shortage icon (bribery).
const ALERT_CARDS: AlertCardDef[] = [
  { bit: ALERT_AGENT_CONSTRUCTION_SHORTAGE, icon: shortageIcon, key: "constructionShortage" },
  { bit: ALERT_AGENT_ON_FIRE, icon: fireIcon, key: "onFire" },
  { bit: ALERT_AGENT_ACCIDENTAL_FIRE, icon: fireIcon, key: "accidentalFire" },
  { bit: ALERT_AGENT_CRIME, icon: shortageIcon, key: "crime" },
  { bit: ALERT_AGENT_CRIME_SIGN, icon: shortageIcon, key: "crimeSign" },
  { bit: ALERT_AGENT_INFRA_DISCONNECTED, icon: infraDisconnectedIcon, key: "infraDisconnected" },
  { bit: ALERT_AGENT_CAPACITY_TIGHT, icon: capacityTightIcon, key: "capacityTight" },
  { bit: ALERT_AGENT_NONCONFORMING, icon: nonconformingIcon, key: "nonconforming" },
  { bit: ALERT_AGENT_LABOR_SHORTAGE, icon: shortageIcon, key: "laborShortage" },
  { bit: ALERT_AGENT_MATERIAL_SHORTAGE, icon: materialShortageIcon, key: "materialShortage" },
  { bit: ALERT_AGENT_HIGH_SKILL_SHORTAGE, icon: shortageIcon, key: "highSkillShortage" },
  { bit: ALERT_AGENT_BUDGET_CAPPED, icon: shortageIcon, key: "budgetCapped" },
];

const WARNING_CARDS: AlertCardDef[] = [
  { bit: ALERT_DISPLAY_FACILITY_WARNING, icon: facilityWarningIcon, key: "facilityWarning" },
  { bit: ALERT_DISPLAY_SANITATION_WARNING, icon: sanitationWarningIcon, key: "sanitationWarning" },
  { bit: ALERT_DISPLAY_INFRA_WARNING, icon: infraWarningIcon, key: "infraWarning" },
];

const FACILITY_CAUSE_ALERTS =
  ALERT_AGENT_INFRA_DISCONNECTED |
  ALERT_AGENT_LABOR_SHORTAGE |
  ALERT_AGENT_MATERIAL_SHORTAGE |
  ALERT_AGENT_HIGH_SKILL_SHORTAGE |
  ALERT_AGENT_BUDGET_CAPPED;

export type AlertCardItem = {
  key: string;
  icon: string;
  title: string;
  description: string;
  action?: AlertAction | null;
};

/** 警告カード一覧の共通描画。action があるカードだけをボタンとして表示する(AgentDetailPanel / PathDetailPanel 共用)。 */
export function AlertCardList({
  cards,
  onAction,
}: {
  cards: AlertCardItem[];
  onAction?: (action: AlertAction) => void;
}) {
  const { t, i18n } = useTranslation();
  if (cards.length === 0) return null;
  const arrow = readingArrow(i18n.language);

  return (
    <div className="agent-detail-alerts">
      {cards.map((card) => {
        const action = card.action && onAction ? card.action : null;
        const body = (
          <>
            <div className="agent-detail-alert-title">
              <img src={card.icon} alt="" className="agent-detail-alert-icon" />
              {card.title}
            </div>
            <div className="agent-detail-alert-desc">
              {card.description}
            </div>
            {action && (
              <div className="agent-detail-alert-action">
                <span>{t(action.labelKey)}</span>
                <span className="agent-detail-alert-arrow" aria-hidden="true">{arrow}</span>
              </div>
            )}
          </>
        );
        if (action) {
          return (
            <button
              className="agent-detail-alert-card agent-detail-alert-card--actionable"
              key={card.key}
              type="button"
              onClick={() => onAction?.(action)}
            >
              {body}
            </button>
          );
        }
        return (
          <div className="agent-detail-alert-card" key={card.key}>
            {body}
          </div>
        );
      })}
    </div>
  );
}

type AgentAlertsPanelProps = {
  /** Combined agent alert bits. Treat unset values (undefined/null) as 0. */
  alert: number | undefined | null;
  /** Spatial warnings on the building and its parcel. Independent of display filters in the 3D view. */
  warning?: number | null;
  /** Warning when a building parcel has no frontage street or sits too far from its frontage street. */
  roadAccessWarning?: RoadAccessWarning | null;
  /** 表示中の経済主体。未指定時は汎用文言・非クリックで描画する。 */
  agent?: Pick<AgentData, "agent_id" | "variant" | "parcel_id" | "public_facility" | "depot_node_id">;
  /** インフラ種別や増設カテゴリの解決に使うマスターデータ。 */
  masterData?: Pick<MasterData, "agents" | "products" | "paths" | "transit"> | null;
  /** 読み取り専用プレイモードでは建設・予算などの編集系アクションを無効化する。 */
  canEdit?: boolean;
  scenarioMode?: boolean;
  /** 詳細パネル内で遷移先として利用可能なタブID一覧。 */
  availableTabs?: readonly string[];
  onAction?: (action: AlertAction) => void;
};

export function AgentAlertsPanel({
  alert,
  warning,
  roadAccessWarning,
  agent,
  masterData,
  canEdit = true,
  scenarioMode = false,
  availableTabs = [],
  onAction,
}: AgentAlertsPanelProps) {
  const { t } = useTranslation();
  const bits = alert ?? 0;
  // 対処につながる原因カードを優先し、原因が不明なときだけ運営不能の総括を残す。
  const warningBits = (bits & FACILITY_CAUSE_ALERTS) !== 0
    ? (warning ?? 0) & ~ALERT_DISPLAY_FACILITY_WARNING
    : warning ?? 0;
  const actionOptions = { canEdit, scenarioMode, availableTabs };
  const activeCards: AlertCardItem[] = [
    ...ALERT_CARDS.filter((card) => (bits & card.bit) !== 0),
    ...WARNING_CARDS.filter((card) => (warningBits & card.bit) !== 0),
  ].map((card) => {
    const textKey = card.key === "infraDisconnected"
      ? resolveInfraConnectionTarget(agent, masterData).textKey
      : card.key;
    return {
      key: card.key,
      icon: card.icon,
      title: t(`agent.alerts.${textKey}.title`),
      description: t(`agent.alerts.${textKey}.description`),
      action: resolveAgentAlertAction(card.key, agent, masterData, actionOptions),
    };
  });
  if (roadAccessWarning) {
    if (roadAccessWarning.kind === "noRoad") {
      activeCards.push({
        key: "noRoadAccess",
        icon: roadFarIcon,
        title: t("agent.alerts.noRoadAccess.title"),
        description: t("agent.alerts.noRoadAccess.description"),
        action: resolveAgentAlertAction("noRoadAccess", agent, masterData, actionOptions),
      });
    } else {
      activeCards.push({
        key: "farFromRoad",
        icon: roadFarIcon,
        title: t("agent.alerts.farFromRoad.title"),
        description: t("agent.alerts.farFromRoad.description", { distance: roadAccessWarning.distanceM }),
        action: resolveAgentAlertAction("farFromRoad", agent, masterData, actionOptions),
      });
    }
  }

  return <AlertCardList cards={activeCards} onAction={onAction} />;
}
