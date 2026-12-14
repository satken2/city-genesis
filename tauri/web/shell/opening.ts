import { emit } from "./events";
import * as host from "./host";
import { sendUiAction } from "./ipc";
import { loadSettings, saveSettings } from "./settings";
import { state } from "./state";

// Numeric stage requested from Unity: 0 to LAST_SCENE are first-launch captions, -1 fades in the mayor's office and opens the menu.
let phase: "splash" | "menu" | number = "splash";
let endingSkip = false;
let promptTutorial = false;
/** 字幕を出す最後の場面。`opening.rs` の LAST_SCENE と揃える。 */
const LAST_SCENE = 3;
let presentedStage: number | null = null;
let presentedCanAdvance = false;
export const getOpeningStage = () => presentedStage;
export const getOpeningCaptionState = () => ({ stage: presentedStage, canAdvance: presentedCanAdvance });

function presentStage(stage: number | null, canAdvance: boolean): void {
  const stageChanged = presentedStage !== stage;
  presentedStage = stage;
  presentedCanAdvance = stage !== null && stage >= 0 && canAdvance;
  if (stageChanged) emit("opening-stage", stage);
  emit("opening-caption-state", { stage: presentedStage, canAdvance: presentedCanAdvance });
}

export const isMenuActive = (): boolean => phase === "menu" && !state.isLoading && state.lastSessionId === null;

export function showMenu(): void {
  if (!isMenuActive()) return;
  host.show("topmenu");
  emit("topmenu:visibility", true);
}

export function hideOpeningForCity(): void {
  if (phase !== "menu") phase = "menu";
  endingSkip = false;
  promptTutorial = false;
  if (presentedStage !== null || presentedCanAdvance) presentStage(null, false);
  host.hide("opening-caption");
  host.hide("topmenu");
  emit("topmenu:visibility", false);
}

export function openingGraphicReady(): void {
  if (phase === "splash") {
    phase = state.isLoading || state.lastSessionId !== null
      ? "menu"
      : loadSettings().first_launch_presented ? -1 : 0;
    if (phase === -1) {
      endingSkip = false;
      promptTutorial = false;
    }
  }
  if (phase === -1) {
    // Expose stage -1 immediately so TopMenu builds the 3D mayor's office behind the blackout.
    presentStage(-1, false);
  }
  if (typeof phase === "number") {
    sendUiAction("opening", null, "opening:stage", phase === -1 ? { stage: -1, skip: endingSkip } : { stage: phase });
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
  if (typeof phase !== "number" || phase < 0 || (!skip && (phase !== stage || !presentedCanAdvance))) return;
  const next = skip || stage === LAST_SCENE ? -1 : stage + 1;
  if (next === -1) {
    endingSkip = skip;
    promptTutorial = !skip;
  }
  sendUiAction("opening", null, "opening:stage", next === -1 ? { stage: -1, skip } : { stage: next });
  phase = next;
}

export function openingShown(stage: unknown, canAdvance = true): void {
  if (typeof stage !== "number" || phase !== stage) return;
  if (stage === -1) {
    const shouldPrompt = promptTutorial;
    endingSkip = false;
    promptTutorial = false;
    phase = "menu";
    presentStage(null, false);
    host.hide("opening-caption");
    showMenu();
    if (shouldPrompt) emit("opening:tutorial-prompt", null);
    else if (state.graphicConnected) sendUiAction("", null, "system:focus", {});
    return;
  }
  const wasSameStage = presentedStage === stage;
  presentStage(stage, canAdvance);
  if (!wasSameStage) {
    if (stage === 0) {
      const settings = loadSettings();
      if (!settings.first_launch_presented) {
        try { saveSettings({ ...settings, first_launch_presented: true }); }
        catch (error) { console.error("Failed to save first-launch notice state", error); }
      }
    }
    host.show("opening-caption");
  }
}
