import { emit } from "./events";
import * as host from "./host";
import { sendUiAction } from "./ipc";
import { loadSettings, saveSettings } from "./settings";
import { state } from "./state";

// Numeric stage requested from Unity: 0 to LAST_SCENE are first-launch captions, -1 fades in the mayor's office and opens the menu.
let phase: "splash" | "menu" | number = "splash";
/** 字幕を出す最後の場面。`opening.rs` の LAST_SCENE と揃える。 */
const LAST_SCENE = 3;
let presentedStage: number | null = null;
export const getOpeningStage = () => presentedStage;

function presentStage(stage: number | null): void {
  presentedStage = stage;
  emit("opening-stage", stage);
}

export const isMenuActive = (): boolean => phase === "menu" && !state.isLoading && state.lastSessionId === null;

export function showMenu(): void {
  if (!isMenuActive()) return;
  host.show("topmenu");
  emit("topmenu:visibility", true);
}

export function hideOpeningForCity(): void {
  if (phase !== "menu") phase = "menu";
  if (presentedStage !== null) presentStage(null);
  host.hide("opening-caption");
  host.hide("topmenu");
  emit("topmenu:visibility", false);
}

export function openingGraphicReady(): void {
  if (phase === "splash") {
    phase = state.isLoading || state.lastSessionId !== null
      ? "menu"
      : loadSettings().first_launch_presented ? -1 : 0;
  }
  if (phase === -1) {
    // Expose stage -1 immediately so TopMenu builds the 3D mayor's office behind the blackout.
    presentStage(-1);
  }
  if (typeof phase === "number") {
    sendUiAction("opening", null, "opening:stage", { stage: phase });
  } else {
    showMenu();
    sendUiAction("opening", null, "opening:stage", { stage: -1 });
  }
}

/** Unity を使わない地図ページや、グラフィックを読み込めない構成に起動待ちを残さない。 */
export function startWithoutOpening(): void {
  if (phase !== "splash") return;
  phase = "menu";
  showMenu();
}

/** Accept skip even while waiting for the next scene to finish rendering. */
export function advanceOpening(stage: number, skip: boolean): void {
  if (typeof phase !== "number" || phase < 0 || (!skip && phase !== stage)) return;
  const next = skip || stage === LAST_SCENE ? -1 : stage + 1;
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
