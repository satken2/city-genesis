/**
 * Full-screen overlay for the first-time guide and window help (port of `src-tauri/src/hud_guide.rs`).
 * The development map page does not create this window, so it shows neither.
 */
import { emit, emitTo } from "./events";
import * as host from "./host";
import { loadSettings, saveSettings } from "./settings";
import { state } from "./state";

export const LABEL = "hud-guide";
const STARTUP_WINDOW_TYPES = ["development_notice", "scenario_start", "mayor_office_letter"];

export type GuideRect = { x: number; y: number; width: number; height: number };

export function createHudGuideWindow(url: string): void {
  host.createWindow(LABEL, { url, placement: host.monitor(), visible: false, title: "Guide" });
}

export function armHudGuide(): void {
  if (host.hasWindow(LABEL) && !loadSettings().hud_guide_presented) state.hudGuide = "waiting";
}

export function isIntroBlocking(): boolean {
  if (!state.gameControlsShown || state.pendingMayorOffice || state.pendingNoticeWindow || state.uiCloaked) return true;
  return [...state.openWindows.values()].some((w) => !w.hidden && STARTUP_WINDOW_TYPES.includes(w.windowType));
}

/** Show the overlay in front while the guide or a window's help is up, and hide it otherwise. */
function refresh(): void {
  if (state.hudGuide === "showing" || state.windowHelp !== null) {
    host.place(LABEL, host.monitor());
    host.show(LABEL);
    host.focus(LABEL);
  } else {
    host.hide(LABEL);
  }
}

export function startHudGuideIfDue(): void {
  if (state.hudGuide !== "waiting" || isIntroBlocking()) return;
  state.hudGuide = "showing";
  emit("hud-guide:active", true);
  refresh();
}

/** Start the first-time HUD guide and any waiting tutorial once startup windows and mayor's office exit complete. */
export function startPostIntroGuidesIfDue(): void {
  if (isIntroBlocking()) return;
  const tutorialToShow = state.tutorialPendingShow ? state.tutorialId : null;
  if (state.tutorialPendingShow) state.tutorialPendingShow = false;
  if (tutorialToShow !== null) host.show("tutorial");
  startHudGuideIfDue();
  if (tutorialToShow !== null) emit("tutorial:show", tutorialToShow);
}

function endGuide(): void {
  const wasShowing = state.hudGuide === "showing";
  state.hudGuide = "idle";
  if (wasShowing) emit("hud-guide:active", false);
}

export function setWindowHelp(target: string | null): void {
  state.windowHelp = target;
  emitTo(LABEL, "window-help:target", target);
  refresh();
}

/** Withdraw the guide and the help when the city closes or another one starts loading. */
export function closeHudGuide(): void {
  endGuide();
  setWindowHelp(null);
}

export function finishHudGuide(): void {
  if (state.hudGuide !== "showing") return;
  saveSettings({ ...loadSettings(), hud_guide_presented: true });
  endGuide();
  refresh();
}

/** Convert the caller iframe's CSS pixels to the overlay's. */
export function reportHudGuideTarget(caller: string, page: number, rect: GuideRect | null): void {
  const from = host.rect(caller), to = host.rect(LABEL);
  const converted = rect && from && to ? { ...rect, x: from.x + rect.x - to.x, y: from.y + rect.y - to.y } : null;
  emitTo(LABEL, "hud-guide:target", { page, rect: converted });
}
