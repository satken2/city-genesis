import { describeError, errorInfo } from "./errors";
import type { TFunction } from "i18next";
import { invoke } from "@tauri-apps/api/core";
import { emit } from "@tauri-apps/api/event";
import { MAX_UNVERIFIED_POPULATION } from "../constants";
import type { EpochReport } from "../components/taskbar/EpochResultWindow";
import type { ExpansionProposal } from "../components/development/CityExpansionProposalWindow";
import { observe } from "../tutorial/bus";
import type { FacilityProposal } from "../components/development/CityFacilityProposalWindow";
import type { QuestNotification } from "../types";
import { showUnlockedAchievements, takeUnlockedAchievements } from "./achievements";
import { buildApiUrl, fetchApi } from "./api";
import { showNotice } from "./confirmDialog";
import { beginEpochPresentation } from "./epochPresentation";
import { STEAM_WISHLIST_LINK } from "./externalLinks";
import { sendSessionReload } from "./ipc";
import epochStartSound from "../assets/sounds/epoch-start.opus";
import { resolveLocalizedText } from "./locale";
import { logInfoToFile } from "./log";
import { showNotification } from "./notification";
import { playSound } from "./playSound";
import { requestSave } from "./saves";
import { loadAppSettings } from "./settings";

/** Maximum epochs per execution in normal play. Does not apply in scenario mode. */
export const MAX_EPOCH_COUNT = 10;

/** Maximum epochs per execution in scenario mode (safeguard against accidentally running tens of thousands). */
export const SCENARIO_MAX_EPOCH_COUNT = 10000;

type EpochResponse = {
  epoch?: number;
  current_date: number;
  epoch_report?: EpochReport;
  completed_quests?: QuestNotification[];
  failed_quests?: QuestNotification[];
  expansion_proposal?: ExpansionProposal | null;
  facility_proposals?: FacilityProposal[];
};

/**
 * completed は計算済みで、結果表示に失敗しても再実行しない。failed は計算前の失敗、population-limit は
 * 未認証での人口上限による拒否。superseded は実行中に都市が切り替わったため、結果を表示しなかったことを示す。
 */
export type EpochExecutionOutcome = "completed" | "failed" | "population-limit" | "superseded";

const POPULATION_LIMIT_ERROR = "UNVERIFIED_POPULATION_LIMIT";

export function showPopulationLimitNotice(t: TFunction, limit = MAX_UNVERIFIED_POPULATION) {
  return showNotice({
    titleKey: "windowType.info_dialog",
    message: describeError({ code: POPULATION_LIMIT_ERROR, params: { limit } }, t),
    link: STEAM_WISHLIST_LINK,
  });
}

/** 左上の結果カード(`hud/EpochResultCard`)へ渡す結果。カードを押すと同じ内容で全画面の結果ウィンドウを開く。 */
export type EpochResultParams = {
  report: EpochReport;
  epochCount: number;
  /** 実行後の日付(1800年1月1日からの日数) */
  currentDate: number;
  completedQuests: QuestNotification[];
  failedQuests: QuestNotification[];
};
export const EPOCH_RESULT_EVENT = "epoch:result";

/**
 * 実行開始から演出の終わりまでHUDとワールドの操作を止め、計算中は街と進捗を表示する。
 * Unityが計算中にコアへ問い合わせず描画できるよう、都市の写しの同期完了を待って計算を始める。
 * 計算が終わったら、設定で止めていなければ都市の自動保存を裏で要求する(保存中の表示はシステムトレイ)。
 * 計算が終わったら夜のまま都市を再取得する。実績を解除していれば花火を打ち上げてから実績を出し、閉じるまで待つ。
 * その後に結果をカードへ渡し、クエスト達成の祝い・道路網拡張の提案を出して演出を終える。演出が終わるとUnityは
 * 日の出へ進む。結果と提案の確認は待たない。
 *
 * 拒否・通信失敗では演出を解除して理由を通知する。未認証の人口上限では、再試行用の確認画面を閉じて
 * Steam ストアへのボタンがあるお知らせを表示する。onStartedは実行の確定時に呼ぶ。
 */
export async function executeEpochs(options: {
  apiBaseUrl: string;
  count: number;
  t: TFunction;
  language: string;
  onStarted?: () => void;
}): Promise<EpochExecutionOutcome> {
  const { apiBaseUrl, count, t, language } = options;
  logInfoToFile(`epoch execution: start count=${count}`);
  let presentation: Awaited<ReturnType<typeof beginEpochPresentation>> | undefined;
  let simulationCompleted = false;
  try {
    presentation = await beginEpochPresentation();
    playSound(epochStartSound);
    options.onStarted?.();
    await presentation.ready;
    if (!await presentation.isCurrent()) return "superseded";
    const url = buildApiUrl(apiBaseUrl, `/api/v1/epochs?count=${count}`);
    logInfoToFile(`epoch execution: POST ${url}`);
    const data = await fetchApi<EpochResponse>(url, { method: "POST" });
    simulationCompleted = true;
    if (!await presentation.isCurrent()) return "superseded";
    if ((await loadAppSettings().catch(() => null))?.autosave !== false) void requestSave({ kind: "autosave" });
    await presentation.hideProgress();
    // 計算済みの結果は、Unityへの演出要求が失敗した場合も表示する。
    await presentation.complete().catch(console.error);
    if (!await presentation.isCurrent()) return "superseded";
    await sendSessionReload().catch(console.error);
    logInfoToFile(`epoch execution: done epoch=${data.epoch ?? "?"}`);

    const quests: QuestNotification[] = data.completed_quests ?? [];
    const achievements = await takeUnlockedAchievements(apiBaseUrl).catch((error: unknown) => {
      console.error("failed to take unlocked achievements", error);
      return [];
    });
    if (!await presentation.isCurrent()) return "superseded";
    if (achievements.length > 0) {
      await presentation.fireworks().catch(console.error);
      if (!await presentation.isCurrent()) return "superseded";
      await showUnlockedAchievements(achievements).catch(console.error);
      if (!await presentation.isCurrent()) return "superseded";
    }
    const failedQuests: QuestNotification[] = data.failed_quests ?? [];
    const toastQuests = quests.filter((q) => q.notify === "toast");
    for (const q of toastQuests) {
      void showNotification({
        message: t("questComplete.toastCompleted", { name: resolveLocalizedText(q.name, language) }),
        durationMs: 5000,
      });
    }
    for (const q of failedQuests) {
      void showNotification({
        message: t("questComplete.toastFailed", { name: resolveLocalizedText(q.name, language) }),
        durationMs: 5000,
      });
    }

    if (data.epoch_report) {
      const result: EpochResultParams = {
        report: data.epoch_report,
        epochCount: count,
        currentDate: Number(data.current_date),
        completedQuests: quests,
        failedQuests,
      };
      await emit(EPOCH_RESULT_EVENT, result);
    }
    if (quests.some((q) => q.notify === "modal")) {
      await invoke("open_registered_window", {
        windowType: "quest_complete",
        params: { extra: { quests, openedAt: Date.now() } },
      });
    }
    if (data.expansion_proposal) {
      // 提案を開く前に、新設道路の範囲を案内へ渡す。片側だけに区画ができても道路を中心に見る。
      const points = data.expansion_proposal.roads.flatMap(road => road.points);
      if (points.length) {
        const xs = points.map(([x]) => x);
        const zs = points.map(([, z]) => z);
        await observe({ expansionBounds: [Math.min(...xs), Math.min(...zs), Math.max(...xs), Math.max(...zs)] }).catch(console.error);
      }
      await invoke("open_registered_window", {
        windowType: "city_expansion_proposal",
        params: { extra: { proposal: data.expansion_proposal } },
      });
    }
    for (const proposal of data.facility_proposals ?? []) {
      await invoke("open_registered_window", {
        windowType: "city_facility_proposal",
        entityId: proposal.category,
        params: { extra: { proposal } },
      });
    }
    await presentation.finish();
    return "completed";
  } catch (error) {
    console.error("failed to execute epoch", error);
    if (presentation && !await presentation.isCurrent().catch(() => true)) return "superseded";
    await presentation?.finish().catch(console.error);
    const { code, params } = errorInfo(error);
    if (!simulationCompleted && code === POPULATION_LIMIT_ERROR) {
      await showPopulationLimitNotice(t, typeof params.limit === "number" ? params.limit : undefined);
      return "population-limit";
    }
    void showNotification({
      message: t("epochConfirm.errorFailed", { reason: describeError(error, t) }),
      durationMs: 8000,
    });
    return simulationCompleted ? "completed" : "failed";
  }
}
