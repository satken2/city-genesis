/**
 * 経済主体・パスの詳細パネルで、押すと確定する操作の確認
 *
 * 題名と実行ボタンは操作名 `<namespace>.action.<操作>`、本文は対象の名前を入れた確認文。
 * 名前を出して確認するので、確認中に詳細パネルが別の対象へ移っても、押したときの対象へ実行してよい。
 * 修繕は現在の耐久度(%)を併記し、放棄は停止と修繕停止の説明を併記する。
 * ウィンドウや確認付き編集UIを開くだけのボタンと、押しても次のターンまで何も起きず押し直せば戻せる
 * 着工・保留・一時停止・再開は確認しない。
 */
import type { TFunction } from "i18next";

import { requestConfirm } from "./confirmDialog";

export type AgentActionId =
  | "purchase"
  | "bulldoze"
  | "cancelBulldoze"
  | "delete"
  | "repair"
  | "rebuild"
  | "abandon"
  | "cancelAbandon";

export type PathActionId =
  | "delete"
  | "bulldoze"
  | "cancelBulldoze"
  | "repair"
  | "rebuild";

export type ActionConfirmOptions = {
  /** 修繕確認に併記する現在の耐久度(0.0〜1.0)。不明なら省略する。 */
  durability?: number | null;
};

const DANGER_ACTIONS = new Set<string>(["delete", "bulldoze"]);

function confirmOperation(
  t: TFunction,
  namespace: "agent" | "path",
  action: string,
  name: string,
  options?: ActionConfirmOptions,
): Promise<boolean> {
  const lines = [t(`agent.actionConfirm.${action}`, { name })];
  if (action === "repair" && options?.durability != null) {
    const percent = Math.round(Math.max(0, Math.min(1, options.durability)) * 100);
    lines.push(t("agent.actionConfirm.currentDurability", { percent }));
  }
  return requestConfirm({
    titleKey: `${namespace}.action.${action}`,
    message: lines.join("\n"),
    confirmLabel: t(`${namespace}.action.${action}`),
    tone: DANGER_ACTIONS.has(action) ? "danger" : "default",
  });
}

export function confirmAgentAction(
  t: TFunction,
  action: AgentActionId,
  name: string,
  options?: ActionConfirmOptions,
): Promise<boolean> {
  return confirmOperation(t, "agent", action, name, options);
}

export function confirmPathAction(
  t: TFunction,
  action: PathActionId,
  name: string,
  options?: ActionConfirmOptions,
): Promise<boolean> {
  return confirmOperation(t, "path", action, name, options);
}
