/**
 * 経済主体の詳細パネルで、押すと確定する操作の確認
 *
 * 題名と実行ボタンは操作名 `agent.action.<操作>`、本文は対象の名前を入れた `agent.actionConfirm.<操作>`。
 * 名前を出して確認するので、確認中に詳細パネルが別の経済主体へ移っても、押したときの対象へ実行してよい。
 * ウィンドウを開くだけのボタン(編集・市庁舎の移転など)と、押しても次のターンまで何も起きず押し直せば戻せる
 * 着工・保留は確認しない。
 */
import type { TFunction } from "i18next";

import { requestConfirm } from "../../utils/confirmDialog";

export type AgentActionId =
  | "purchase"
  | "bulldoze"
  | "cancelBulldoze"
  | "pause"
  | "resume"
  | "delete"
  | "repair"
  | "rebuild"
  | "abandon"
  | "cancelAbandon";

const DANGER_ACTIONS = new Set<AgentActionId>(["delete", "bulldoze"]);

export function confirmAgentAction(t: TFunction, action: AgentActionId, name: string): Promise<boolean> {
  return requestConfirm({
    titleKey: `agent.action.${action}`,
    message: t(`agent.actionConfirm.${action}`, { name }),
    confirmLabel: t(`agent.action.${action}`),
    tone: DANGER_ACTIONS.has(action) ? "danger" : "default",
  });
}
