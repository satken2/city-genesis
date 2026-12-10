import { emit } from "./events";
import * as host from "./host";
import { sendUiAction } from "./ipc";
import { loadSettings, saveSettings } from "./settings";
import { state } from "./state";

// 数値は Unity に要求した場面。-1 は演出の終了応答待ち。
let phase: "splash" | "menu" | number = "splash";
let presentedStage: number | null = null;
export const getOpeningStage = () => presentedStage;

function presentStage(stage: number | null): void {
  presentedStage = stage;
  emit("opening-stage", stage);
}

export function showMenu(): void {
  if (phase === "menu" && !state.isLoading && state.lastSessionId === null) host.show("topmenu");
}

export function hideOpeningForCity(): void {
  if (typeof phase === "number") phase = "menu";
  if (presentedStage !== null) presentStage(null);
  host.hide("opening-caption");
  host.hide("topmenu");
}

export function openingGraphicReady(): void {
  if (phase === "splash") {
    phase = state.isLoading || state.lastSessionId !== null || loadSettings().first_launch_presented ? "menu" : 0;
  }
  if (typeof phase === "number") sendUiAction("opening", null, "opening:stage", { stage: phase });
  else showMenu();
}

/** Unity を使わない地図ページや、グラフィックを読み込めない構成に起動待ちを残さない。 */
export function startWithoutOpening(): void {
  if (phase !== "splash") return;
  phase = "menu";
  showMenu();
}

/** スキップは次の景色の描画を待っている間も受け付ける。 */
export function advanceOpening(stage: number, skip: boolean): void {
  if (typeof phase !== "number" || phase < 0 || (!skip && phase !== stage)) return;
  const next = skip || stage === 3 ? -1 : stage + 1;
  sendUiAction("opening", null, "opening:stage", { stage: next });
  phase = next;
}

export function openingShown(stage: unknown): void {
  if (typeof stage !== "number" || phase !== stage) return;
  if (stage === -1) {
    phase = "menu";
    presentStage(null);
    host.hide("opening-caption");
    showMenu();
    return;
  }
  if (stage === 0) {
    const settings = loadSettings();
    if (!settings.first_launch_presented) {
      try { saveSettings({ ...settings, first_launch_presented: true }); }
      catch (error) { console.error("Failed to save first-launch notice state", error); }
    }
  }
  presentStage(stage);
  host.show("opening-caption");
}
